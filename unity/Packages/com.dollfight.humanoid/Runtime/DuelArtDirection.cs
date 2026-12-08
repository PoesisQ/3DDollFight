using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace DollFight
{
    /// <summary>Owns the local arena art and one-time, pose-preserving HUD portraits.</summary>
    [DefaultExecutionOrder(12500)]
    public sealed class DuelArtDirection : MonoBehaviour
    {
        static readonly Color Pink = new Color(0.953f, 0.22f, 0.616f);
        static readonly Color Cyan = new Color(0.251f, 0.812f, 1);
        readonly List<Object> owned = new List<Object>();
        readonly RenderTexture[] portraits = new RenderTexture[2];
        readonly Transform[,] shadows = new Transform[2, 2];
        readonly Material[,] shadowMaterials = new Material[2, 2];
        readonly Transform[] primaryShadows = new Transform[2];
        readonly Material[] primaryShadowMaterials = new Material[2];
        readonly Material[] teamMaterials = new Material[2];
        readonly Light[] teamLights = new Light[2];
        readonly float[] teamBoost = new float[2];
        readonly List<GroundPulse> groundPulses = new List<GroundPulse>(12);
        DuelFeedback feedback;
        DollFightDemo demo;

        sealed class GroundPulse
        {
            public GameObject gameObject;
            public Material material;
            public Color color;
            public float age = -1, duration, radius;
        }
        Transform artRoot;
        Shader surfaceShader, unlitShader;
        bool portraitCaptureStarted;

        public Texture Portrait(int player) => player >= 0 && player < portraits.Length ? portraits[player] : null;

        public void Initialize(DollFightDemo owner, Shader surface, Shader unlit)
        {
            demo = owner; surfaceShader = surface; unlitShader = unlit;
            artRoot = new GameObject("DollFight authored arena art").transform;
            artRoot.SetParent(transform, false);
            if (demo.createDefaultEnvironment) BuildUndergroundArena();
            BuildLighting();
            BuildContactShadows();
            BuildGroundImpacts();
            if (demo.createDefaultEnvironment) BuildLightCones();
        }

        public void BindFeedback(DuelFeedback events)
        {
            if (feedback != null) { feedback.Impacted -= OnImpact; feedback.Cleared -= OnCleared; }
            feedback = events;
            if (feedback != null) { feedback.Impacted += OnImpact; feedback.Cleared += OnCleared; }
        }

        T Own<T>(T item) where T : Object { owned.Add(item); return item; }

        Material Surface(string name, Color color, float smoothness = .16f, float metallic = 0)
        {
            var material = Own(new Material(surfaceShader) { name = name, color = color });
            material.SetFloat("_Glossiness", smoothness); material.SetFloat("_Metallic", metallic);
            return material;
        }

        Material Flat(string name, Color color) => Own(new Material(unlitShader) { name = name, color = color });

        GameObject Box(string name, Vector3 position, Vector3 size, Material material)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube); go.name = name;
            go.transform.SetParent(artRoot, false); go.transform.position = position; go.transform.localScale = size;
            go.GetComponent<Renderer>().sharedMaterial = material;
            // These props are presentation only. Actor and cloth collision remain unchanged.
            Destroy(go.GetComponent<Collider>());
            return go;
        }

        void Beam(string name, Vector3 a, Vector3 b, float width, Material material)
        {
            var go = Box(name, (a + b) * .5f, new Vector3(width, (b - a).magnitude, width), material);
            go.transform.rotation = Quaternion.FromToRotation(Vector3.up, b - a);
        }

        public void BuildLiveCourt(bool floating)
        {
            const float edge = LiveArena.HalfWidth;
            var stone = Surface("Live court stone", floating ? new Color(.38f, .44f, .50f) : new Color(.38f, .35f, .31f));
            var trim = Surface("Live court edge", floating ? new Color(.82f, .63f, .27f) : new Color(.55f, .50f, .42f));
            float depth = floating ? 2.1f : 3.4f;
            Box("Duel platform", Vector3.down * .12f, new Vector3(edge * 2, .24f, depth), stone);
            for (int sign = -1; sign <= 1; sign += 2)
            {
                Box("Boundary inlay", new Vector3(sign * (edge - .032f), .003f, 0), new Vector3(.064f, .006f, depth), trim);
                if (!floating)
                    Box("Court parapet", new Vector3(sign * (edge + .09f), .25f, 0), new Vector3(.18f, .5f, depth), stone);
            }
        }

        void BuildUndergroundArena()
        {
            var concrete = Surface("Worn concrete / Poly Haven CC0", new Color(.38f, .39f, .4f), .12f);
            concrete.mainTexture = Resources.Load<Texture2D>("DollFight/Textures/concrete_floor_worn_001_diff_1k");
            concrete.mainTextureScale = new Vector2(5, 4);
            var normal = Resources.Load<Texture2D>("DollFight/Textures/concrete_floor_worn_001_nor_gl_1k");
            if (normal != null) { concrete.SetTexture("_BumpMap", normal); concrete.SetFloat("_BumpScale", .58f); concrete.EnableKeyword("_NORMALMAP"); }
            Box("Worn concrete fighting floor", new Vector3(0, -.08f, 0), new Vector3(18, .16f, 14), concrete);
            var wall = Surface("Charcoal concrete", new Color(.19f, .205f, .225f), .08f);
            wall.mainTexture = concrete.mainTexture; wall.mainTextureScale = new Vector2(4.5f, 1.4f);
            if (normal != null) { wall.SetTexture("_BumpMap", normal); wall.SetFloat("_BumpScale", .35f); wall.EnableKeyword("_NORMALMAP"); }
            var metal = Surface("Blackened steel", new Color(.033f, .043f, .055f), .36f, .52f);
            var panel = Surface("Recessed blue steel panels", new Color(.057f, .075f, .094f), .26f, .28f);
            var paint = Surface("Faded ivory arena paint", new Color(.47f, .49f, .43f), .06f);
            var yellow = Surface("Safety ochre paint", new Color(.54f, .39f, .09f), .08f);
            var pink = Flat("P1 magenta light", Pink * .77f);
            var cyan = Flat("P2 cyan light", Cyan * .77f);
            teamMaterials[0] = pink; teamMaterials[1] = cyan;
            var lamp = Flat("Warm overhead diffuser", new Color(.82f, .68f, .43f));
            Box("Rear concrete wall", new Vector3(0, 2.3f, -3.85f), new Vector3(16, 4.6f, .3f), wall);
            for (int i = -3; i <= 3; i++)
            {
                float x = i * 2.15f;
                Box("Inset service panel", new Vector3(x, 1.55f, -3.66f), new Vector3(1.94f, 2.65f, .055f), panel);
                Box("Vertical steel support", new Vector3(x - 1.04f, 2.25f, -3.55f), new Vector3(.11f, 4.5f, .17f), metal);
                Box("Panel lower cross member", new Vector3(x, .39f, -3.53f), new Vector3(2.05f, .09f, .12f), metal);
                if (Mathf.Abs(i) > 1)
                    Beam("Braced outer structure", new Vector3(x - .9f, .5f, -3.52f), new Vector3(x + .9f, 2.85f, -3.52f), .065f, metal);
            }
            Box("Rear structural header", new Vector3(0, 3.43f, -3.52f), new Vector3(16, .2f, .3f), metal);
            Box("Rear concrete skirting", new Vector3(0, .13f, -3.52f), new Vector3(16, .25f, .3f), metal);
            foreach (int side in new[] { -1, 1 })
            {
                var accent = side < 0 ? pink : cyan;
                Box("Low team light channel", new Vector3(side * 3.05f, .41f, -3.44f), new Vector3(3.2f, .036f, .045f), accent);
                Box("Team light upright", new Vector3(side * 4.73f, 1.72f, -3.44f), new Vector3(.045f, 2.65f, .045f), accent);
                Box("Equipment pedestal", new Vector3(side * 5.15f, .47f, -2.6f), new Vector3(.6f, .94f, .68f), metal);
                Box("Pedestal face inset", new Vector3(side * 5.15f, .6f, -2.245f), new Vector3(.43f, .24f, .018f), panel);
                Box("Overhead lamp housing", new Vector3(side * 3.5f, 3.48f, -1.8f), new Vector3(1.7f, .14f, .35f), metal);
                Box("Overhead lamp diffuser", new Vector3(side * 3.5f, 3.4f, -1.8f), new Vector3(1.48f, .018f, .24f), lamp);
                Box("Floor perimeter tape", new Vector3(side * 3.5f, .006f, -.35f), new Vector3(.055f, .008f, 4.9f), paint);
                for (int i = 0; i < 7; i++)
                {
                    var stripe = Box("Floor safety slash", new Vector3(side * 3.72f, .008f, -2.35f + i * .66f), new Vector3(.42f, .009f, .1f), yellow);
                    stripe.transform.rotation = Quaternion.Euler(0, -35, 0);
                }
            }
            Box("Floor centre stroke", new Vector3(0, .007f, 0), new Vector3(.028f, .008f, .45f), paint);
            Box("Floor centre stroke", new Vector3(0, .007f, 0), new Vector3(.45f, .008f, .028f), paint);
            BatchFixedProps();
            GroundRing(2.25f, .025f, paint);
            var stencil = Flat("Original wall stencil", new Color(.24f, .29f, .33f));
            Lettering("Original DollFight wall identity", "DOLL / FIGHT", new Vector3(0, 2.64f, -3.47f), .052f, stencil);
            Lettering("Arena identifier", "UNDERGROUND    //    01", new Vector3(0, 2.29f, -3.46f), .012f, stencil);
        }

        void BatchFixedProps()
        {
            // Batch before adding text, moving shadows, and impact effects. Unity
            // keeps per-prop visibility, materials, and real-time light selection.
            var filters = artRoot.GetComponentsInChildren<MeshFilter>();
            var meshes = new HashSet<Mesh>();
            foreach (var filter in filters) meshes.Add(filter.sharedMesh);
            StaticBatchingUtility.Combine(artRoot.gameObject);

            int batched = 0;
            foreach (var filter in filters)
            {
                if (!filter.GetComponent<MeshRenderer>().isPartOfStaticBatch) continue;
                batched++;
                if (meshes.Add(filter.sharedMesh)) Own(filter.sharedMesh);
            }
            Debug.Log($"DollFight arena: {batched}/{filters.Length} fixed props in static GPU buffers.");
        }

        void Lettering(string label, string text, Vector3 position, float size, Material material)
        {
            var go = new GameObject(label); go.transform.SetParent(artRoot, false); go.transform.position = position;
            go.transform.rotation = Quaternion.Euler(0, 180, 0);
            var mesh = go.AddComponent<TextMesh>(); mesh.text = text; mesh.anchor = TextAnchor.MiddleCenter;
            mesh.alignment = TextAlignment.Center; mesh.fontSize = 100; mesh.characterSize = size;
            mesh.color = material.color;
            var font = Resources.Load<Font>("DollFight/Fonts/BarlowCondensed-ExtraBoldItalic");
            if (font != null) { mesh.font = font; go.GetComponent<MeshRenderer>().sharedMaterial = font.material; }
        }

        void GroundRing(float radius, float thickness, Material material)
        {
            const int count = 128;
            var vertices = new Vector3[(count + 1) * 2]; var triangles = new int[count * 6];
            for (int i = 0; i <= count; i++)
            {
                float angle = i * Mathf.PI * 2 / count; var radial = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                vertices[i * 2] = radial * (radius - thickness); vertices[i * 2 + 1] = radial * radius;
                if (i == count) continue;
                int t = i * 6, v = i * 2;
                triangles[t] = v; triangles[t + 1] = v + 2; triangles[t + 2] = v + 1;
                triangles[t + 3] = v + 1; triangles[t + 4] = v + 2; triangles[t + 5] = v + 3;
            }
            var mesh = Own(new Mesh { name = "Original arena painted circle", vertices = vertices, triangles = triangles });
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            var go = new GameObject("Faded painted fighting circle"); go.transform.SetParent(artRoot, false); go.transform.position = Vector3.up * .009f;
            go.AddComponent<MeshFilter>().sharedMesh = mesh; go.AddComponent<MeshRenderer>().sharedMaterial = material;
        }

        void BuildLighting()
        {
            bool studio = demo.createDefaultEnvironment;
            RenderSettings.fog = studio;
            if (studio)
            {
                RenderSettings.fogMode = FogMode.ExponentialSquared;
                RenderSettings.fogColor = new Color(.12f, .135f, .18f);
                RenderSettings.fogDensity = .032f;
            }
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = studio ? new Color(.5f, .54f, .59f) : new Color(.36f, .4f, .48f);
            RenderSettings.ambientEquatorColor = studio ? new Color(.32f, .35f, .39f) : new Color(.23f, .26f, .32f);
            RenderSettings.ambientGroundColor = studio ? new Color(.2f, .21f, .23f) : new Color(.14f, .15f, .18f);
            var key = NewLight("Warm soft arena key", LightType.Directional,
                studio ? new Color(1, .96f, .9f) : new Color(1, .9f, .79f), studio ? 1.05f : .82f);
            key.transform.rotation = studio ? Quaternion.Euler(42, 155, 0) : Quaternion.Euler(48, -32, 0);
            key.shadows = LightShadows.Soft; key.shadowStrength = studio ? .38f : .65f;
            key.shadowBias = .005f; key.shadowNormalBias = .015f;
            var fill = NewLight("Cool portrait fill", LightType.Directional,
                studio ? new Color(.72f, .82f, 1) : new Color(.61f, .76f, 1), studio ? .4f : .24f);
            fill.transform.rotation = studio ? Quaternion.Euler(30, -30, 0) : Quaternion.Euler(24, 145, 0);
            var rim = NewLight("Soft rear edge light", LightType.Directional, new Color(.67f, .8f, 1), studio ? .32f : .29f);
            rim.transform.rotation = studio ? Quaternion.Euler(28, -15, 0) : Quaternion.Euler(22, 180, 0);
            if (!studio) return;
            // A low, camera-side fill opens faces beneath hair and the FBX hat.
            // It affects the characters without lifting the dark arena backdrop.
            var faceFill = NewLight("Character camera-side soft fill", LightType.Directional, new Color(.91f, .95f, 1), .42f);
            faceFill.transform.rotation = Quaternion.Euler(12, 180, 0);
            faceFill.cullingMask = (1 << 8) | (1 << 10) | (1 << 12) | (1 << 13);
            foreach (int side in new[] { -1, 1 })
            {
                var light = NewLight("Team wall wash", LightType.Point, side < 0 ? Pink : Cyan, 1.05f);
                light.transform.position = new Vector3(side * 3.8f, 1.4f, -2.6f); light.range = 4;
                teamLights[side < 0 ? 0 : 1] = light;
            }
        }

        Light NewLight(string name, LightType type, Color color, float intensity)
        {
            var light = new GameObject(name).AddComponent<Light>(); light.transform.SetParent(artRoot, false);
            light.type = type; light.color = color; light.intensity = intensity;
            light.cullingMask = ~(1 << 31); light.shadows = LightShadows.None; return light;
        }

        void BuildContactShadows()
        {
            var shader = Resources.Load<Shader>("DollFight/Shaders/ContactShadow");
            if (shader == null) return;
            var texture = Own(new Texture2D(64, 64, TextureFormat.RGBA32, false) { name = "Soft contact falloff", wrapMode = TextureWrapMode.Clamp });
            var pixels = new Color[64 * 64];
            for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++)
            {
                float r = new Vector2((x + .5f) / 32 - 1, (y + .5f) / 32 - 1).magnitude;
                pixels[y * 64 + x] = new Color(1, 1, 1, Mathf.Pow(Mathf.Clamp01(1 - r * r), 3));
            }
            texture.SetPixels(pixels); texture.Apply();
            for (int p = 0; p < 2; p++) for (int f = 0; f < 2; f++)
            {
                var material = Own(new Material(shader) { name = "Soft sole contact", mainTexture = texture, color = new Color(.018f, .022f, .033f, .32f) });
                var go = GameObject.CreatePrimitive(PrimitiveType.Quad); go.name = "Soft sole ground contact";
                go.transform.SetParent(artRoot, false); Destroy(go.GetComponent<Collider>());
                go.GetComponent<Renderer>().sharedMaterial = material; go.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                go.transform.rotation = Quaternion.Euler(90, 0, 0); go.SetActive(false);
                shadows[p, f] = go.transform; shadowMaterials[p, f] = material;
            }
            for (int p = 0; p < 2; p++)
            {
                var material = Own(new Material(shader) { name = "Primary weight contact", mainTexture = texture,
                    color = new Color(.012f, .016f, .029f, .25f) });
                var go = GameObject.CreatePrimitive(PrimitiveType.Quad); go.name = "Primary weight ground contact";
                go.transform.SetParent(artRoot, false); Destroy(go.GetComponent<Collider>());
                var renderer = go.GetComponent<Renderer>();
                renderer.sharedMaterial = material; renderer.shadowCastingMode = ShadowCastingMode.Off;
                go.transform.rotation = Quaternion.Euler(90, 0, 0); go.SetActive(false);
                primaryShadows[p] = go.transform; primaryShadowMaterials[p] = material;
            }
        }

        void LateUpdate()
        {
            if (demo == null || !demo.Ready) return;
            float dt = Mathf.Min(Time.unscaledDeltaTime, .05f);
            for (int p = 0; p < 2; p++)
            {
                Transform left = null, right = null;
                for (int f = 0; f < 2; f++)
                {
                    var shadow = shadows[p, f]; if (shadow == null) continue;
                    var foot = demo.Actors[p].Bones[f == 0 ? 13 : 17];
                    if (f == 0) left = foot; else right = foot;
                    float height = Mathf.Max(0, foot.position.y - .07f);
                    float strength = Mathf.Clamp01(1 - height / .55f);
                    shadow.gameObject.SetActive(strength > .01f);
                    shadow.position = new Vector3(foot.position.x, .012f, foot.position.z);
                    shadow.localScale = new Vector3(.44f + height * .2f, .3f + height * .2f, 1);
                    shadowMaterials[p, f].color = new Color(.018f, .022f, .033f, .34f * strength * strength);
                }
                UpdatePrimaryShadow(p, left, right);
            }
            UpdateTeamLights(dt);
            UpdateGroundImpulses(dt);
        }

        void UpdatePrimaryShadow(int player, Transform left, Transform right)
        {
            var shadow = primaryShadows[player];
            if (shadow == null || left == null || right == null) return;
            float leftHeight = Mathf.Max(0, left.position.y - .07f), rightHeight = Mathf.Max(0, right.position.y - .07f);
            float leftWeight = 1 / (1 + leftHeight * 5), rightWeight = 1 / (1 + rightHeight * 5);
            Vector3 centre = (left.position * leftWeight + right.position * rightWeight) / (leftWeight + rightWeight);
            float strength = Mathf.Clamp01(1 - Mathf.Min(leftHeight, rightHeight) / .72f);
            float span = Vector2.Distance(new Vector2(left.position.x, left.position.z), new Vector2(right.position.x, right.position.z));
            shadow.gameObject.SetActive(strength > .01f);
            shadow.position = new Vector3(centre.x, .010f, centre.z);
            shadow.localScale = new Vector3(.68f + span * .34f, .43f + span * .12f, 1);
            primaryShadowMaterials[player].color = new Color(.012f, .016f, .029f, .28f * strength * strength);
        }

        void UpdateTeamLights(float dt)
        {
            var frame = demo.CurrentFrame;
            for (int p = 0; p < 2; p++)
            {
                teamBoost[p] = Mathf.MoveTowards(teamBoost[p], 0, dt * 1.65f);
                bool full = frame?.power != null && frame.power.Length > p && frame.power[p] >= LiveCombat.FullPower &&
                    frame.ultimateUsed != null && frame.ultimateUsed.Length > p && !frame.ultimateUsed[p] &&
                    frame.ultimateCooldown != null && frame.ultimateCooldown.Length > p && frame.ultimateCooldown[p] <= 0 &&
                    frame.roundState == "fighting";
                float breath = .76f + .11f * Mathf.Sin(Time.unscaledTime * 2.1f + p * 1.7f);
                float flare = teamBoost[p] + (full ? .55f + .16f * Mathf.Sin(Time.unscaledTime * 8) : 0);
                Color team = p == 0 ? Pink : Cyan;
                if (teamMaterials[p] != null)
                {
                    Color strip = team * (breath + flare * 1.65f); strip.a = 1;
                    teamMaterials[p].color = strip;
                }
                if (teamLights[p] != null) teamLights[p].intensity = .85f + breath * .35f + flare * 2.25f;
            }
        }

        void OnImpact(DuelImpact impact)
        {
            var contact = impact.contact;
            if (contact == null) return;
            if (contact.attacker >= 0 && contact.attacker < 2 &&
                (contact.comboCount > 1 || impact.heavy || impact.kind == DuelImpactKind.GuardBreak))
                teamBoost[contact.attacker] = Mathf.Max(teamBoost[contact.attacker], contact.comboCount > 1 ? 1.15f : .82f);
            bool groundHit = impact.kind == DuelImpactKind.GuardBreak || impact.kind == DuelImpactKind.Hit && impact.heavy;
            if (!groundHit || contact.defender < 0 || contact.defender > 1 || demo.Actors == null ||
                demo.Actors.Length <= contact.defender || demo.Actors[contact.defender] == null ||
                demo.Actors[contact.defender].Bones == null) return;
            Vector3 at = demo.Actors[contact.defender].Bones[0].position;
            GroundImpact(at, impact.color, impact.kind == DuelImpactKind.GuardBreak ? 1.2f : 1);
        }

        void OnCleared()
        {
            System.Array.Clear(teamBoost, 0, teamBoost.Length);
            foreach (var pulse in groundPulses) { pulse.age = -1; pulse.gameObject.SetActive(false); }
        }

        public void GroundImpact(Vector3 at, Color color, float strength = 1)
        {
            float gain = feedback != null ? Mathf.Clamp(feedback.intensity, 0, 1.5f) : 1f;
            if (groundPulses.Count == 0 || !DuelParticleDirector.Enabled || gain <= 0) return;
            GroundPulse chosen = groundPulses[0];
            foreach (var pulse in groundPulses)
            {
                if (pulse.age < 0) { chosen = pulse; break; }
                if (chosen.age >= 0 && pulse.age / pulse.duration > chosen.age / chosen.duration) chosen = pulse;
            }
            chosen.age = 0;
            chosen.duration = Mathf.Lerp(.32f, .48f, Mathf.Clamp01(strength));
            chosen.radius = Mathf.Lerp(.55f, 1.15f, Mathf.Clamp01(strength));
            chosen.color = new Color(color.r, color.g, color.b, Mathf.Clamp01(.78f * gain));
            chosen.gameObject.transform.position = new Vector3(at.x, .024f, at.z);
            chosen.gameObject.SetActive(true);
        }

        void UpdateGroundImpulses(float dt)
        {
            foreach (var pulse in groundPulses)
            {
                if (pulse.age < 0) continue;
                pulse.age += dt;
                if (pulse.age >= pulse.duration || !DuelParticleDirector.Enabled)
                { pulse.age = -1; pulse.gameObject.SetActive(false); continue; }
                float t = pulse.age / pulse.duration;
                float diameter = Mathf.Lerp(.12f, pulse.radius * 2, Mathf.Sqrt(t));
                pulse.gameObject.transform.localScale = new Vector3(diameter, diameter, 1);
                Color color = pulse.color; color.a *= Mathf.Pow(1 - t, 1.7f);
                pulse.material.color = color;
            }
        }

        void BuildGroundImpacts()
        {
            var shader = Resources.Load<Shader>("DollFight/Shaders/ContactShadow");
            if (shader == null) return;
            var texture = Own(new Texture2D(64, 64, TextureFormat.RGBA32, false) { name = "Ground shock ring", wrapMode = TextureWrapMode.Clamp });
            var pixels = new Color[64 * 64];
            for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++)
            {
                float r = new Vector2((x + .5f) / 32 - 1, (y + .5f) / 32 - 1).magnitude;
                // A clear leading edge and softer trailing ripple both fade before the quad boundary.
                float edge = Mathf.Exp(-Mathf.Pow((r - .78f) / .043f, 2));
                float wake = .32f * Mathf.Exp(-Mathf.Pow((r - .62f) / .075f, 2));
                float alpha = edge + wake;
                pixels[y * 64 + x] = new Color(1, 1, 1, alpha);
            }
            texture.SetPixels(pixels); texture.Apply();
            for (int i = 0; i < 12; i++)
            {
                var material = Own(new Material(shader) { name = "Ground shock ring", mainTexture = texture, color = Color.clear });
                var go = GameObject.CreatePrimitive(PrimitiveType.Quad); go.name = "Expanding ground impact";
                go.transform.SetParent(artRoot, false); go.transform.rotation = Quaternion.Euler(90, 0, 0);
                Destroy(go.GetComponent<Collider>());
                var renderer = go.GetComponent<Renderer>(); renderer.sharedMaterial = material; renderer.shadowCastingMode = ShadowCastingMode.Off;
                go.SetActive(false);
                groundPulses.Add(new GroundPulse { gameObject = go, material = material });
            }
        }

        void BuildLightCones()
        {
            var shader = Resources.Load<Shader>("DollFight/Shaders/LightCone");
            if (shader == null || !shader.isSupported) return;
            const int segments = 32;
            var vertices = new Vector3[(segments + 1) * 2];
            var uv = new Vector2[vertices.Length];
            var triangles = new int[segments * 6];
            for (int i = 0; i <= segments; i++)
            {
                float angle = i * Mathf.PI * 2 / segments;
                Vector3 radial = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                vertices[i * 2] = radial * .23f;
                vertices[i * 2 + 1] = radial * 1.28f + Vector3.down * 3.28f;
                uv[i * 2] = new Vector2(i / (float)segments, 0);
                uv[i * 2 + 1] = new Vector2(i / (float)segments, 1);
                if (i == segments) continue;
                int t = i * 6, v = i * 2;
                triangles[t] = v; triangles[t + 1] = v + 2; triangles[t + 2] = v + 1;
                triangles[t + 3] = v + 1; triangles[t + 4] = v + 2; triangles[t + 5] = v + 3;
            }
            var mesh = Own(new Mesh { name = "Fake volumetric cone", vertices = vertices, triangles = triangles, uv = uv });
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            foreach (int side in new[] { -1, 1 })
            {
                var material = Own(new Material(shader) { name = "Soft overhead volume",
                    color = side < 0 ? new Color(1f, .77f, .68f, .15f) : new Color(.62f, .82f, 1f, .14f) });
                var go = new GameObject("Fake volumetric overhead beam");
                go.transform.SetParent(artRoot, false); go.transform.position = new Vector3(side * 3.5f, 3.38f, -1.8f);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.AddComponent<MeshRenderer>(); renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
                renderer.lightProbeUsage = LightProbeUsage.Off; renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }
        }

        public void CapturePortraits()
        {
            if (portraitCaptureStarted) return;
            portraitCaptureStarted = true; StartCoroutine(CaptureAfterPose());
        }

        IEnumerator CaptureAfterPose()
        {
            // Capture the evaluated world pose, never a temporary bind/portrait pose.
            yield return new WaitForEndOfFrame();
            if (demo == null || !demo.Ready) yield break;
            var cameraObject = new GameObject("One-time local portrait camera");
            var camera = cameraObject.AddComponent<Camera>(); camera.enabled = false;
            var portraitLight = cameraObject.AddComponent<Light>();
            portraitLight.type = LightType.Directional; portraitLight.color = new Color(1, .97f, .93f);
            portraitLight.intensity = .7f; portraitLight.shadows = LightShadows.None;
            camera.cameraType = CameraType.Preview; camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.clear; camera.nearClipPlane = .035f; camera.farClipPlane = 4;
            camera.allowHDR = false; camera.allowMSAA = true; camera.fieldOfView = 34;
            var previousActive = RenderTexture.active;
            try
            {
                for (int p = 0; p < 2; p++)
                {
                    var actor = demo.Actors[p]; var head = actor.Bones[4].position;
                    Vector3 facing = demo.Actors[1 - p].Bones[0].position - actor.Bones[0].position;
                    facing.y = 0; facing.Normalize(); if (facing.sqrMagnitude < .5f) facing = p == 0 ? Vector3.left : Vector3.right;
                    Vector3 side = Vector3.Cross(Vector3.up, facing);
                    Vector3 target = head - Vector3.up * .03f;
                    // Face/shoulder crops deliberately let the broad hat leave frame.
                    camera.fieldOfView = 34;
                    float distance = 1.07f;
                    camera.transform.position = target + facing * distance + side * .19f + Vector3.up * .015f;
                    camera.transform.LookAt(target); camera.aspect = .8f;
                    // Native Gaussian rendering respects these masks; Preview additionally skips its callbacks.
                    camera.cullingMask = (1 << (8 + p * 2)) | (1 << (12 + p));
                    portraitLight.cullingMask = camera.cullingMask;
                    portraits[p] = new RenderTexture(320, 400, 24, RenderTextureFormat.ARGB32)
                    { name = "P" + (p + 1) + " transparent portrait", antiAliasing = 4 };
                    portraits[p].Create(); camera.targetTexture = portraits[p]; camera.Render(); camera.targetTexture = null;
                }
            }
            finally { camera.targetTexture = null; RenderTexture.active = previousActive; Destroy(cameraObject); }
        }

        void OnDestroy()
        {
            if (feedback != null) { feedback.Impacted -= OnImpact; feedback.Cleared -= OnCleared; }
            StopAllCoroutines();
            foreach (var portrait in portraits) if (portrait != null) { portrait.Release(); Destroy(portrait); }
            foreach (var item in owned) if (item != null) Destroy(item);
            if (artRoot != null) Destroy(artRoot.gameObject);
        }
    }
}
