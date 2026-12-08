using System;
using UnityEngine;

namespace DollFight
{
    /// <summary>
    /// Anime-style world particles for every stage: ambient motes/petals, impact
    /// bursts driven by the single DuelFeedback consumer, landing dust, ultimate
    /// auras and the KO celebration. Purely visual; it reads the evaluated pose
    /// and settled frames and never writes gameplay, physics or skeleton state.
    /// </summary>
    [DefaultExecutionOrder(13500)]
    public sealed class DuelParticleDirector : MonoBehaviour
    {
        /// <summary>Arena-camera-only layer: player insets skip hit flashes drawn on top of fists.</summary>
        public const int ArenaFxLayer = 27;
        /// <summary>Session-wide switch shared by the HUD settings and scene reloads.</summary>
        public static bool Enabled = true;

        static readonly Color Pink = new Color(1f, .25f, .66f), Cyan = new Color(.28f, .84f, 1f);
        static readonly Color Gold = new Color(1f, .8f, .3f), Mint = new Color(.48f, 1f, .78f), Ice = new Color(.45f, .74f, 1f);
        static readonly Color Hot = new Color(1f, .97f, .9f);

        DollFightDemo demo;
        DuelArtDirection art;
        DuelFeedback feedback;
        DuelScreenEffects screen;
        AnimeParticleLayer ambient, impacts;
        static readonly int[] LimbBones = { 7, 10, 13, 17 };
        readonly float[,] footHeight = new float[2, 2];
        readonly bool[,] footKnown = new bool[2, 2];
        readonly Vector3[,] limbPos = new Vector3[2, 4];
        readonly Vector3[,] ribbonTangent = new Vector3[2, 4];
        readonly bool[,] limbKnown = new bool[2, 4];
        readonly float[,] swingClock = new float[2, 4];
        readonly float[] auraClock = new float[2], dangerClock = new float[2], fistClock = new float[2];
        float ambientClock, sparkleClock, celebrateClock, finishAge;
        bool wasFinished, initialized, prewarmed;
        int winner = -1;
        string stage;

        public int AmbientCount => ambient?.Count ?? 0;
        public int ImpactCount => impacts?.Count ?? 0;

        public void Initialize(DollFightDemo owner, DuelScreenEffects effects)
        {
            if (initialized) return;
            demo = owner;
            art = owner.GetComponent<DuelArtDirection>();
            feedback = owner.Feedback;
            screen = effects;
            var shader = Resources.Load<Shader>("DollFight/Shaders/AnimeParticle");
            if (shader == null || !shader.isSupported) { enabled = false; return; }
            ambient = new AnimeParticleLayer("Anime ambient particles", transform, shader, 1200, 0, false);
            impacts = new AnimeParticleLayer("Anime impact particles", transform, shader, 2600, ArenaFxLayer, true);
            impacts.Boost = 1.5f;
            ambient.Boost = 1.35f;
            if (feedback != null) { feedback.Impacted += OnImpact; feedback.Cleared += OnCleared; }
            stage = owner.SelectedStageId;
            initialized = true;
        }

        void OnDestroy()
        {
            if (feedback != null) { feedback.Impacted -= OnImpact; feedback.Cleared -= OnCleared; }
            ambient?.Dispose(); impacts?.Dispose();
            ambient = impacts = null;
        }

        void OnCleared()
        {
            impacts?.Clear();
            screen?.ClearKicks();
            Array.Clear(limbKnown, 0, limbKnown.Length);
            Array.Clear(footKnown, 0, footKnown.Length);
        }

        static Color PlayerColor(int player) => player == 0 ? Pink : Cyan;
        static Color Hdr(Color c, float gain) => new Color(c.r * gain, c.g * gain, c.b * gain, c.a);
        static Color Mix(Color a, Color b, float t) { var c = Color.Lerp(a, b, t); c.a = 1; return c; }

        Camera ArenaCamera => demo != null ? demo.MainCamera : null;

        // ---------------------------------------------------------------- ambient

        float AmbientTarget => stage == "cloud" ? 240 : stage == "saint-maurice" ? 260 : 230;

        void Prewarm()
        {
            var camera = ArenaCamera;
            if (camera == null) return;
            int target = Mathf.RoundToInt(AmbientTarget);
            for (int i = 0; i < target; i++) SpawnAmbient(camera, true);
        }

        Vector3 InView(Camera camera, float near, float far)
        {
            var point = new Vector3(ambient.Range(-.08f, 1.08f), ambient.Range(-.05f, 1.1f), ambient.Range(near, far));
            return camera.ViewportToWorldPoint(point);
        }

        void SpawnAmbient(Camera camera, bool prewarm)
        {
            float roll = ambient.Random01();
            var p = new AnimeParticle { fadeIn = 1.4f, endSize = -1, turbulence = .22f };
            if (stage == "cloud")
            {
                if (roll < .55f)
                {
                    // Drifting sakura petals: alpha-blended, fluttering, carried by a light breeze.
                    p.shape = AnimeParticleShape.Petal;
                    p.position = InView(camera, 1.6f, 9f) + Vector3.up * ambient.Range(.4f, 1.6f);
                    p.velocity = new Vector3(ambient.Range(.15f, .4f), ambient.Range(-.32f, -.14f), ambient.Range(-.08f, .12f));
                    p.size = ambient.Range(.028f, .05f);
                    float blush = ambient.Random01();
                    p.color = Color.Lerp(new Color(1f, .62f, .78f, .95f), new Color(1f, .9f, .95f, .95f), blush);
                    p.life = ambient.Range(7, 11); p.spin = ambient.Range(-2.4f, 2.4f); p.rotation = ambient.Range(0, 6.28f);
                    p.turbulence = .55f;
                }
                else if (roll < .8f)
                {
                    p.shape = AnimeParticleShape.Glow;
                    p.position = InView(camera, 1.5f, 10f);
                    p.velocity = ambient.InsideSphere() * .06f + Vector3.up * .05f;
                    p.size = ambient.Range(.012f, .026f);
                    p.color = new Color(1f, .92f, .78f, ambient.Range(.35f, .7f));
                    p.life = ambient.Range(6, 10);
                }
                else
                {
                    p.shape = AnimeParticleShape.Sparkle;
                    p.position = InView(camera, 2.5f, 10f);
                    p.velocity = Vector3.up * ambient.Range(.02f, .08f);
                    p.size = ambient.Range(.03f, .06f);
                    p.color = new Color(.85f, .93f, 1f, ambient.Range(.45f, .85f));
                    p.life = ambient.Range(1.6f, 3.2f); p.fadeIn = .5f; p.turbulence = 0;
                }
            }
            else if (stage == "saint-maurice")
            {
                if (roll < .82f)
                {
                    // Golden dust suspended in the nave's light.
                    p.shape = AnimeParticleShape.Glow;
                    p.position = InView(camera, 1.4f, 11f);
                    p.velocity = ambient.InsideSphere() * .05f + Vector3.up * .025f;
                    p.size = ambient.Range(.01f, .026f);
                    p.color = Color.Lerp(new Color(1f, .78f, .42f), new Color(1f, .93f, .78f), ambient.Random01());
                    p.color.a = ambient.Range(.3f, .75f);
                    p.life = ambient.Range(7, 12); p.turbulence = .12f;
                }
                else
                {
                    p.shape = AnimeParticleShape.Sparkle;
                    p.position = InView(camera, 2.5f, 11f);
                    p.velocity = Vector3.up * ambient.Range(.01f, .05f);
                    p.size = ambient.Range(.03f, .065f);
                    p.color = new Color(1f, .86f, .55f, ambient.Range(.4f, .8f));
                    p.life = ambient.Range(1.5f, 3); p.fadeIn = .5f; p.turbulence = 0;
                }
            }
            else
            {
                if (roll < .74f)
                {
                    // Warm dust motes hanging in the overhead lamps.
                    p.shape = AnimeParticleShape.Glow;
                    p.position = InView(camera, 1.2f, 9f);
                    p.velocity = ambient.InsideSphere() * .05f + Vector3.up * .02f;
                    p.size = ambient.Range(.008f, .02f);
                    p.color = new Color(1f, .86f, .66f, ambient.Range(.25f, .6f));
                    p.life = ambient.Range(6, 10); p.turbulence = .16f;
                }
                else if (roll < .9f)
                {
                    // Neon embers rising from the team light channels on the rear wall.
                    float side = ambient.Random01() < .5f ? -1 : 1;
                    p.shape = AnimeParticleShape.Glow;
                    p.position = new Vector3(side * ambient.Range(2.2f, 5.0f), ambient.Range(.2f, 1.4f), ambient.Range(-3.4f, -2.3f));
                    p.velocity = new Vector3(ambient.Range(-.04f, .04f), ambient.Range(.1f, .3f), ambient.Range(-.02f, .04f));
                    p.size = ambient.Range(.008f, .016f);
                    p.color = Hdr(Mix(side < 0 ? Pink : Cyan, Hot, .25f), 1.25f); p.color.a = ambient.Range(.45f, .85f);
                    p.life = ambient.Range(3.5f, 6.5f); p.turbulence = .28f;
                }
                else
                {
                    p.shape = AnimeParticleShape.Sparkle;
                    p.position = InView(camera, 2.5f, 8f);
                    p.velocity = Vector3.up * ambient.Range(.01f, .04f);
                    p.size = ambient.Range(.025f, .05f);
                    p.color = new Color(1f, .95f, .85f, ambient.Range(.35f, .7f));
                    p.life = ambient.Range(1.4f, 2.6f); p.fadeIn = .45f; p.turbulence = 0;
                }
            }
            if (prewarm) p.age = ambient.Range(0, p.life * .9f);
            ambient.Emit(p);
        }

        // ---------------------------------------------------------------- impacts

        Vector3 StrikeAxis(DuelContact contact)
        {
            if (demo?.Actors == null || contact.attacker < 0 || contact.attacker > 1 || contact.defender < 0 || contact.defender > 1)
                return ArenaCamera != null ? ArenaCamera.transform.right : Vector3.right;
            Vector3 a = demo.Actors[contact.attacker].Bones[0].position, d = demo.Actors[contact.defender].Bones[0].position;
            Vector3 axis = d - a; axis.y = 0;
            return axis.sqrMagnitude > 1e-4f ? axis.normalized : Vector3.right;
        }

        void OnImpact(DuelImpact impact)
        {
            if (!Enabled || impacts == null || impact.contact == null) return;
            float strength = feedback != null ? Mathf.Clamp(feedback.intensity, 0, 1.5f) : 1;
            if (strength <= 0) return;
            float density = Mathf.Lerp(.5f, 1.15f, strength / 1.5f);
            Vector3 at = impact.world, axis = StrikeAxis(impact.contact);
            bool ultimate = impact.contact.action == "ultimate";
            switch (impact.kind)
            {
                case DuelImpactKind.Clash:
                    int sparks = Mathf.RoundToInt(14 * density);
                    Sparks(at, axis, Ice, sparks, 4.4f, 1.2f);
                    Sparks(at, -axis, Gold, sparks, 4.4f, 1.2f);
                    impacts.Emit(new AnimeParticle { shape = AnimeParticleShape.Ring, position = at, color = Hdr(Hot, 1.6f),
                        size = .04f, endSize = .68f, life = .24f });
                    break;
                case DuelImpactKind.Block: GuardBurst(at, axis, Ice, false, density); break;
                case DuelImpactKind.Parry: GuardBurst(at, axis, Mint, true, density); break;
                case DuelImpactKind.Dodge: DodgeTrail(impact, density); break;
                case DuelImpactKind.Glancing: Sparks(at, axis, new Color(.85f, .88f, .95f), Mathf.RoundToInt(7 * density), 2.6f, .9f); break;
                case DuelImpactKind.GuardBreak: StrikeBurst(at, axis, Gold, 1.55f, density, true); break;
                default:
                    float heavy = impact.heavy ? 1.3f : 1;
                    if (ultimate) heavy = 1.9f;
                    StrikeBurst(at, axis, ultimate ? impact.color : PlayerColor(impact.contact.attacker), heavy, density, impact.heavy || ultimate);
                    break;
            }
            if (screen != null && strength > 0)
            {
                if (ultimate) screen.Kick(.35f, .22f, .012f, .05f, .45f);
                else if (impact.kind == DuelImpactKind.GuardBreak) screen.Kick(.12f, .12f, .009f, .025f, .3f, new Color(1, .95f, .8f));
                else if (impact.heavy && impact.kind == DuelImpactKind.Hit) screen.Kick(0, 0, .0035f * strength, .012f * strength, .18f);
            }
        }

        void StrikeBurst(Vector3 at, Vector3 axis, Color accent, float scale, float density, bool heavy)
        {
            var camera = ArenaCamera;
            Vector3 right = camera != null ? camera.transform.right : Vector3.right, up = camera != null ? camera.transform.up : Vector3.up;
            // Manga hit spark: a spiky white-hot flash with a coloured fringe.
            impacts.Emit(new AnimeParticle { shape = AnimeParticleShape.Burst, position = at, color = Hdr(Mix(accent, Hot, .35f), 1.25f),
                size = .1f * scale, endSize = .3f * scale, life = .15f, rotation = impacts.Range(0, 6.28f) });
            impacts.Emit(new AnimeParticle { shape = AnimeParticleShape.Glow, position = at, color = Hdr(Hot, 1.1f),
                size = .15f * scale, endSize = .03f * scale, life = .13f });
            impacts.Emit(new AnimeParticle { shape = AnimeParticleShape.Glow, position = at, color = new Color(accent.r, accent.g, accent.b, .55f),
                size = .24f * scale, endSize = .1f * scale, life = .22f });
            impacts.Emit(new AnimeParticle { shape = AnimeParticleShape.Ring, position = at, color = Hdr(accent, 1.6f),
                size = .05f, endSize = .5f * scale, life = .3f });
            if (heavy)
                impacts.Emit(new AnimeParticle { shape = AnimeParticleShape.Ring, position = at, color = Hdr(Hot, 1.3f),
                    size = .04f, endSize = .82f * scale, life = .42f });
            // Radial anime impact lines in the camera plane.
            int lines = Mathf.RoundToInt((heavy ? 14 : 9) * density);
            for (int i = 0; i < lines; i++)
            {
                float a = i * 2.39996f + impacts.Range(-.2f, .2f);
                Vector3 dir = right * Mathf.Cos(a) + up * Mathf.Sin(a);
                impacts.Emit(new AnimeParticle { shape = AnimeParticleShape.Streak, position = at + dir * .05f,
                    velocity = dir * impacts.Range(5.5f, 8.5f) * scale, color = Hdr(Mix(accent, Hot, .65f), 1.5f),
                    size = .007f * scale, endSize = .002f, life = impacts.Range(.09f, .15f), stretch = .045f, drag = 6 });
            }
            Sparks(at, axis, accent, Mathf.RoundToInt((heavy ? 26 : 16) * density), 3.6f * scale, scale);
            int stars = Mathf.RoundToInt((heavy ? 12 : 7) * density);
            for (int i = 0; i < stars; i++)
            {
                Vector3 v = (axis * 1.4f + impacts.OnSphere() * 1.7f + Vector3.up * .6f) * impacts.Range(.8f, 1.4f);
                impacts.Emit(new AnimeParticle { shape = AnimeParticleShape.Sparkle, position = at, velocity = v,
                    color = Hdr(Mix(accent, Hot, impacts.Range(.2f, .7f)), 1.4f), size = impacts.Range(.03f, .055f) * scale, endSize = 0,
                    life = impacts.Range(.38f, .65f), drag = 3.2f, gravity = 1.2f, rotation = impacts.Range(-.3f, .3f) });
            }
            if (!heavy) return;
            int shards = Mathf.RoundToInt(10 * density);
            for (int i = 0; i < shards; i++)
            {
                Vector3 v = (axis * 1.8f + impacts.OnSphere() * 2.2f + Vector3.up * 1.4f) * impacts.Range(.7f, 1.3f);
                impacts.Emit(new AnimeParticle { shape = AnimeParticleShape.Shard, position = at, velocity = v,
                    color = Hdr(Mix(accent, Hot, .3f), 1.3f), size = impacts.Range(.018f, .034f) * scale, endSize = .006f,
                    life = impacts.Range(.45f, .8f), drag = 1.6f, gravity = 5.5f, rotation = impacts.Range(0, 6.28f), spin = impacts.Range(-14, 14) });
            }
        }

        void Sparks(Vector3 at, Vector3 axis, Color accent, int count, float speed, float scale)
        {
            for (int i = 0; i < count; i++)
            {
                Vector3 v = (axis * 1.2f + impacts.OnSphere() * 1.25f + Vector3.up * .35f).normalized * speed * impacts.Range(.55f, 1.25f);
                impacts.Emit(new AnimeParticle { shape = AnimeParticleShape.Streak, position = at, velocity = v,
                    color = Hdr(Mix(accent, Hot, impacts.Range(.35f, .8f)), 1.6f), size = impacts.Range(.006f, .011f) * scale, endSize = .002f,
                    life = impacts.Range(.2f, .42f), stretch = .035f, drag = 2.6f, gravity = 4.5f });
            }
        }

        void GuardBurst(Vector3 at, Vector3 axis, Color accent, bool parry, float density)
        {
            // Cup the incoming strike. The church and underground cameras see opposite sides of the duel.
            Camera camera = ArenaCamera;
            Vector3 incoming = camera != null ? camera.transform.InverseTransformDirection(-axis) : -axis;
            float rotation = Mathf.Atan2(incoming.y, incoming.x);
            Vector3 center = at + axis * .08f;
            impacts.Emit(new AnimeParticle { shape = AnimeParticleShape.GuardArc, position = center, rotation = rotation,
                color = accent, size = .18f, endSize = parry ? .62f : .45f, life = parry ? .36f : .28f });
            impacts.Emit(new AnimeParticle { shape = AnimeParticleShape.Glow, position = at, color = Hdr(accent, 1.2f),
                size = parry ? .34f : .24f, endSize = .05f, life = .2f });
            if (parry)
            {
                impacts.Emit(new AnimeParticle { shape = AnimeParticleShape.GuardArc, position = center, rotation = rotation + Mathf.PI,
                    velocity = axis * .72f, drag = 2, color = Mix(accent, Hot, .35f),
                    size = .15f, endSize = .46f, life = .29f });
                impacts.Emit(new AnimeParticle { shape = AnimeParticleShape.Sparkle, position = at, color = Hdr(Mix(accent, Hot, .5f), 1.6f),
                    size = .16f, endSize = .02f, life = .32f, rotation = .3f });
            }
            int count = Mathf.RoundToInt((parry ? 14 : 9) * density);
            for (int i = 0; i < count; i++)
            {
                Vector3 v = (-axis * .6f + impacts.OnSphere() * 1.4f + Vector3.up * .4f) * impacts.Range(1.2f, 2.4f);
                impacts.Emit(new AnimeParticle { shape = i % 3 == 0 ? AnimeParticleShape.Sparkle : AnimeParticleShape.Streak,
                    position = at, velocity = v, color = Hdr(Mix(accent, Hot, impacts.Range(.2f, .6f)), 1.5f),
                    size = i % 3 == 0 ? impacts.Range(.025f, .04f) : impacts.Range(.005f, .009f), endSize = 0,
                    life = impacts.Range(.22f, .4f), stretch = i % 3 == 0 ? 0 : .03f, drag = 3, gravity = 2.5f });
            }
        }

        void DodgeTrail(DuelImpact impact, float density)
        {
            int defender = impact.contact.defender;
            if (demo?.Actors == null || defender < 0 || defender > 1) return;
            var bones = demo.Actors[defender].Bones;
            int count = Mathf.RoundToInt(22 * density);
            for (int i = 0; i < count; i++)
            {
                Vector3 from = bones[Mathf.Clamp(impacts.Random01() < .5f ? 2 : (int)impacts.Range(0, 19), 0, 18)].position;
                impacts.Emit(new AnimeParticle { shape = i % 4 == 0 ? AnimeParticleShape.Sparkle : AnimeParticleShape.Glow,
                    position = from + impacts.InsideSphere() * .12f, velocity = impacts.InsideSphere() * .4f + Vector3.up * .3f,
                    color = Hdr(new Color(.62f, 1f, 1f), 1.3f), size = i % 4 == 0 ? .04f : .03f, endSize = 0,
                    life = impacts.Range(.35f, .6f), drag = 2 });
            }
        }

        // ---------------------------------------------------------------- per frame

        void LateUpdate()
        {
            if (!initialized || demo == null || !demo.Ready) return;
            bool visible = Enabled && !demo.SelectionOpen;
            if (!visible && impacts.Visible) impacts.Clear();
            ambient.Visible = impacts.Visible = visible;
            float dt = Mathf.Min(Time.unscaledDeltaTime, .05f);
            var camera = ArenaCamera;
            var frame = demo.CurrentFrame;
            bool active = !demo.IntroLocked && !demo.SelectionOpen &&
                (demo.LiveMode ? !demo.LivePaused && (frame?.roundState == "fighting" || frame?.roundState == "ready") : demo.playing);
            Vector3 wind = stage == "cloud" ? new Vector3(.25f, 0, .05f) : Vector3.zero;
            // The newest ribbon endpoint is the current pose and must be drawn at age zero.
            if (visible) impacts.Simulate(dt, wind);
            if (demo.Actors != null && demo.Actors.Length == 2 && demo.Actors[0] != null && demo.Actors[1] != null)
                SwingTrails(active, dt, visible);
            if (!visible) return;
            if (!prewarmed && demo.EnvironmentReady && camera != null) { prewarmed = true; Prewarm(); }
            if (camera != null && prewarmed)
            {
                float target = AmbientTarget;
                ambientClock += dt * target / 7f;
                int guard = 0;
                while (ambientClock >= 1 && guard++ < 64) { ambientClock -= 1; if (ambient.Count < target * 1.15f) SpawnAmbient(camera, false); }
            }
            if (demo.Actors != null && demo.Actors.Length == 2 && demo.Actors[0] != null && demo.Actors[1] != null)
            {
                FootDust(active, dt);
                Auras(frame, dt);
                Finish(frame, dt);
            }
            ambient.Simulate(dt, wind);
            ambient.Upload();
            impacts.Upload();
        }

        void SwingTrails(bool active, float dt, bool visuals)
        {
            if (!active || dt <= 1e-4f)
            {
                Array.Clear(limbKnown, 0, limbKnown.Length);
                demo.Soundscape?.ResetSwings();
                return;
            }
            float trailGain = feedback != null ? Mathf.Clamp(feedback.intensity, 0f, 1.5f) : 1f;
            for (int p = 0; p < 2; p++)
            {
                Color accent = PlayerColor(p);
                var bones = demo.Actors[p].Bones;
                for (int l = 0; l < 4; l++)
                {
                    var bone = bones[LimbBones[l]];
                    if (bone == null) continue;
                    Vector3 current = bone.position;
                    if (!limbKnown[p, l])
                    {
                        limbPos[p, l] = current;
                        limbKnown[p, l] = true;
                        ribbonTangent[p, l] = Vector3.zero;
                        swingClock[p, l] = 0;
                        continue;
                    }
                    Vector3 previous = limbPos[p, l];
                    Vector3 delta = current - previous;
                    limbPos[p, l] = current;
                    float dist = delta.magnitude;
                    float speed = dist / dt;
                    float threshold = l >= 2 ? 2.35f : 2.55f;
                    if (dist > .65f || speed < threshold)
                    {
                        swingClock[p, l] = 0;
                        ribbonTangent[p, l] = Vector3.zero;
                        demo.Soundscape?.Swing(p, l, false, 0);
                        continue;
                    }

                    float intensity = Mathf.InverseLerp(threshold, 7.2f, speed);
                    demo.Soundscape?.Swing(p, l, true, intensity);
                    if (!visuals || trailGain <= 0)
                    {
                        swingClock[p, l] = 0;
                        ribbonTangent[p, l] = Vector3.zero;
                        continue;
                    }
                    Vector3 tangent = ribbonTangent[p, l];
                    Color pigment = accent;
                    pigment.a = Mathf.Clamp01(.76f * trailGain);
                    impacts.Emit(new AnimeParticle
                    {
                        shape = AnimeParticleShape.Ribbon, position = current, ribbonStart = previous,
                        ribbonStartTangent = Vector3.Dot(delta, tangent) > 0 ? tangent : Vector3.zero,
                        ribbonSampleTime = dt, size = l >= 2 ? .037f : .026f, life = .15f, color = pigment
                    });
                    ribbonTangent[p, l] = delta;
                    swingClock[p, l] += dt * Mathf.Lerp(0, 24, intensity);
                    while (swingClock[p, l] >= 1)
                    {
                        swingClock[p, l] -= 1;
                        impacts.Emit(new AnimeParticle {
                            shape = AnimeParticleShape.Sparkle, position = Vector3.Lerp(previous, current, impacts.Random01()),
                            velocity = delta.normalized * .52f + impacts.InsideSphere() * .4f,
                            color = Mix(accent, Hot, .45f), size = impacts.Range(.018f, .030f), endSize = 0,
                            life = impacts.Range(.18f, .30f), drag = 2.5f, rotation = impacts.Range(-.5f, .5f)
                        });
                    }
                }
            }
        }

        void FootDust(bool active, float dt)
        {
            Color dust = stage == "cloud" ? new Color(1f, .97f, .92f, .5f) : stage == "saint-maurice" ? new Color(.86f, .8f, .7f, .42f) :
                new Color(.66f, .67f, .7f, .42f);
            for (int p = 0; p < 2; p++)
                for (int f = 0; f < 2; f++)
                {
                    var foot = demo.Actors[p].Bones[f == 0 ? 13 : 17];
                    if (foot == null) continue;
                    float height = foot.position.y - .07f;
                    float previous = footHeight[p, f];
                    bool known = footKnown[p, f];
                    footHeight[p, f] = height; footKnown[p, f] = true;
                    if (!active || !known || dt <= 0) continue;
                    float speed = (height - previous) / dt;
                    if (previous > .07f && height <= .035f && speed < -.55f)
                    {
                        Vector3 at = new Vector3(foot.position.x, .03f, foot.position.z);
                        int puffs = 7;
                        for (int i = 0; i < puffs; i++)
                        {
                            float a = i * (6.2832f / puffs) + ambient.Range(-.3f, .3f);
                            Vector3 out_ = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                            ambient.Emit(new AnimeParticle { shape = AnimeParticleShape.Puff, position = at + out_ * .05f,
                                velocity = out_ * ambient.Range(.5f, 1.1f) + Vector3.up * ambient.Range(.08f, .25f), color = dust,
                                size = ambient.Range(.035f, .05f), endSize = ambient.Range(.11f, .16f), life = ambient.Range(.45f, .7f), drag = 4.5f });
                        }
                        ambient.Emit(new AnimeParticle { shape = AnimeParticleShape.Sparkle, position = at + Vector3.up * .03f,
                            color = Hdr(PlayerColor(p), 1.2f), size = .05f, endSize = 0, life = .22f });
                        if (previous > .16f || speed < -1.4f)
                            art?.GroundImpact(at, PlayerColor(p), Mathf.Clamp01(Mathf.Max(previous * 2.2f, -speed * .32f)));
                    }
                }
        }

        void Auras(DuelFrame frame, float dt)
        {
            if (frame == null) return;
            bool finished = demo.MatchFinished;
            for (int p = 0; p < 2; p++)
            {
                var bones = demo.Actors[p].Bones;
                bool ultimateReady = demo.LiveMode && frame.power != null && frame.power.Length > p && frame.power[p] == LiveCombat.FullPower &&
                    frame.ultimateUsed != null && frame.ultimateUsed.Length > p && !frame.ultimateUsed[p] &&
                    frame.ultimateCooldown != null && frame.ultimateCooldown.Length > p && frame.ultimateCooldown[p] <= 0 &&
                    frame.roundState == "fighting";
                bool comboReady = demo.LiveMode && !ultimateReady && frame.power != null && frame.power.Length > p &&
                    frame.power[p] >= LiveCombat.ComboCost && frame.comboCooldown != null && frame.comboCooldown.Length > p &&
                    frame.comboCooldown[p] <= 0 && frame.roundState == "fighting";
                bool ultimateActive = demo.LiveMode && demo.ActiveUltimate != null;
                bool celebrating = finished && winner == p;
                if (ultimateReady || celebrating || ultimateActive)
                {
                    auraClock[p] += dt * (ultimateActive ? 48 : celebrating ? 26 : 40);
                    Color c = ultimateActive ? demo.ActiveUltimateArt.color : ultimateReady ? demo.SelectedCharacter(p).ultimate.color : Mix(PlayerColor(p), Gold, .45f);
                    while (auraClock[p] >= 1)
                    {
                        auraClock[p] -= 1;
                        Vector3 hip = bones[0].position;
                        float a = ambient.Range(0, 6.2832f), r = ambient.Range(.18f, .42f);
                        Vector3 at = new Vector3(hip.x + Mathf.Cos(a) * r, ambient.Range(.02f, hip.y * 1.9f), hip.z + Mathf.Sin(a) * r);
                        bool star = ambient.Random01() < .34f;
                        ambient.Emit(new AnimeParticle { shape = star ? AnimeParticleShape.Sparkle : AnimeParticleShape.Glow, position = at,
                            velocity = new Vector3(-Mathf.Cos(a) * .05f, ambient.Range(.55f, 1.25f), -Mathf.Sin(a) * .05f),
                            color = Hdr(Mix(c, Hot, ambient.Range(0, .35f)), 1.7f), size = star ? ambient.Range(.03f, .05f) : ambient.Range(.014f, .03f),
                            endSize = 0, life = ambient.Range(.7f, 1.2f), turbulence = .25f, drag = .4f });
                    }
                }
                else auraClock[p] = 0;

                if (comboReady)
                {
                    fistClock[p] += dt * 12f;
                    while (fistClock[p] >= 1f)
                    {
                        fistClock[p] -= 1f;
                        var wrist = bones[ambient.Random01() < .5f ? 7 : 10];
                        if (wrist != null)
                        {
                            impacts.Emit(new AnimeParticle
                            {
                                shape = ambient.Random01() < .45f ? AnimeParticleShape.Sparkle : AnimeParticleShape.Glow,
                                position = wrist.position + impacts.InsideSphere() * .055f,
                                velocity = Vector3.up * impacts.Range(.18f, .42f) + impacts.InsideSphere() * .08f,
                                color = Hdr(Mix(PlayerColor(p), Gold, .35f), 1.45f),
                                size = impacts.Range(.016f, .030f),
                                endSize = 0,
                                life = impacts.Range(.32f, .55f),
                                turbulence = .2f
                            });
                        }
                    }
                }
                else fistClock[p] = 0;
                float hp = frame.health != null && frame.health.Length > p ? frame.health[p] : 100;
                float maxHp = demo.LiveMode && frame.maxHealth != null && frame.maxHealth.Length > p ? Mathf.Max(1, frame.maxHealth[p]) : 100;
                bool danger = !finished && hp > 0 && hp <= maxHp * .25f;
                if (danger)
                {
                    dangerClock[p] += dt * 9;
                    while (dangerClock[p] >= 1)
                    {
                        dangerClock[p] -= 1;
                        Vector3 chest = bones[2].position;
                        ambient.Emit(new AnimeParticle { shape = AnimeParticleShape.Glow, position = chest + ambient.InsideSphere() * .28f,
                            velocity = Vector3.up * ambient.Range(.3f, .7f) + ambient.InsideSphere() * .1f,
                            color = Hdr(new Color(1f, .3f, .12f, .9f), 1.6f), size = ambient.Range(.01f, .02f), endSize = 0,
                            life = ambient.Range(.6f, 1f), turbulence = .4f });
                    }
                }
                else dangerClock[p] = 0;
            }
        }

        void Finish(DuelFrame frame, float dt)
        {
            bool finished = demo.MatchFinished;
            if (!finished) { wasFinished = false; winner = -1; finishAge = 0; return; }
            if (!wasFinished)
            {
                wasFinished = true; finishAge = 0;
                winner = frame?.matchWinner ?? -1;
                bool knockout = frame != null && (demo.LiveMode ? frame.roundReason == "knockout" || frame.roundReason == "double_ko" : demo.KnockoutMode);
                if (knockout && Enabled)
                {
                    for (int p = 0; p < 2; p++)
                    {
                        if (winner == p) continue;
                        Vector3 chest = demo.Actors[p].Bones[2].position;
                        Color accent = winner >= 0 ? PlayerColor(winner) : Gold;
                        StrikeBurst(chest, (chest - demo.Actors[1 - p].Bones[0].position).normalized, accent, 2.1f, 1.2f, true);
                        for (int i = 0; i < 3; i++)
                            impacts.Emit(new AnimeParticle { shape = AnimeParticleShape.Ring, position = chest, color = Hdr(i == 1 ? Hot : accent, 1.5f),
                                size = .05f, endSize = 1.2f + i * .55f, life = .5f + i * .12f });
                    }
                    screen?.Kick(.6f, .22f, .012f, .08f, .7f);
                }
            }
            finishAge += dt;
            if (winner < 0 || finishAge > 7) return;
            // Confetti sparkle shower over the arena for the real winner.
            var camera = ArenaCamera;
            if (camera == null) return;
            celebrateClock += dt * (finishAge < 2.5f ? 46 : 16);
            Color team = PlayerColor(winner);
            while (celebrateClock >= 1)
            {
                celebrateClock -= 1;
                Vector3 at = camera.ViewportToWorldPoint(new Vector3(ambient.Range(.05f, .95f), 1.05f, ambient.Range(2.2f, 5.5f)));
                float roll = ambient.Random01();
                if (roll < .5f)
                    ambient.Emit(new AnimeParticle { shape = AnimeParticleShape.Petal, position = at,
                        velocity = new Vector3(ambient.Range(-.3f, .3f), ambient.Range(-.9f, -.5f), ambient.Range(-.2f, .2f)),
                        color = Color.Lerp(team, Color.white, ambient.Range(.15f, .55f)), size = ambient.Range(.03f, .05f),
                        life = ambient.Range(3.5f, 5f), spin = ambient.Range(-3, 3), rotation = ambient.Range(0, 6.28f), turbulence = .6f, fadeIn = .2f });
                else
                    ambient.Emit(new AnimeParticle { shape = roll < .78f ? AnimeParticleShape.Sparkle : AnimeParticleShape.Glow, position = at,
                        velocity = new Vector3(ambient.Range(-.2f, .2f), ambient.Range(-.8f, -.35f), 0),
                        color = Hdr(roll < .64f ? Gold : Mix(team, Hot, .3f), 1.5f), size = ambient.Range(.025f, .05f), endSize = .005f,
                        life = ambient.Range(2.2f, 3.6f), turbulence = .3f, fadeIn = .15f });
            }
        }
    }
}
