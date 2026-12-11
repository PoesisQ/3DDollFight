using System;
using UnityEngine;

namespace DollFight
{
    /// <summary>Contact, limb and landing effects driven by evaluated combat poses.</summary>
    [DefaultExecutionOrder(13500)]
    public sealed class DuelParticleDirector : MonoBehaviour
    {
        /// <summary>Arena-camera-only layer: player insets skip hit flashes drawn on top of fists.</summary>
        public const int ArenaFxLayer = 27;
        /// <summary>Session-wide switch shared by the HUD settings and scene reloads.</summary>
        public static bool Enabled = true;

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
        readonly float[] auraClock = new float[2];
        readonly float[] palmClock = new float[2];
        float ambientClock, mistClock;
        bool wasFinished, initialized, ambientPrewarmed;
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
            ambient = new AnimeParticleLayer("Anime ambient particles", transform, shader, 1600, 0, false);
            impacts = new AnimeParticleLayer("Anime impact particles", transform, shader, 4096, ArenaFxLayer, true);
            impacts.Boost = 1.6f;
            ambient.Boost = 1.45f;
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

        static Color PlayerColor(int player) => DuelUiArt.TeamPrimary(player);
        static Color Hdr(Color c, float gain) => new Color(c.r * gain, c.g * gain, c.b * gain, c.a);
        static Color Mix(Color a, Color b, float t) { var c = Color.Lerp(a, b, t); c.a = 1; return c; }

        Camera ArenaCamera => demo.MainCamera;

        Vector3 StrikeAxis(DuelContact contact)
        {
            if (demo?.Actors == null || contact.attacker < 0 || contact.attacker > 1 || contact.defender < 0 || contact.defender > 1)
                return ArenaCamera != null ? ArenaCamera.transform.right : Vector3.right;
            Vector3 axis = demo.Actors[contact.defender].Bones[0].position - demo.Actors[contact.attacker].Bones[0].position;
            axis.y = 0;
            return axis.sqrMagnitude > 1e-4f ? axis.normalized : Vector3.right;
        }

        float CameraAngle(Vector3 worldDir)
        {
            Camera cam = ArenaCamera;
            Vector3 local = cam != null ? cam.transform.InverseTransformDirection(worldDir) : worldDir;
            return Mathf.Atan2(local.y, local.x);
        }

        void OnImpact(DuelImpact impact)
        {
            if (!Enabled || impacts == null || impact.contact == null) return;
            float strength = feedback != null ? Mathf.Clamp(feedback.intensity, 0, 1.5f) : 1;
            if (strength <= 0) return;
            float density = Mathf.Lerp(.55f, 1.25f, strength / 1.5f);
            Vector3 at = impact.world, axis = StrikeAxis(impact.contact);
            bool ultimate = impact.contact.action == "ultimate";
            switch (impact.kind)
            {
                case DuelImpactKind.Clash:
                    int sparks = Mathf.RoundToInt(18 * density);
                    impacts.Emit(new AnimeParticle { shape = AnimeParticleShape.SlashCross, position = at,
                        color = Hdr(Hot, 2.2f), size = .34f, endSize = .58f, life = .17f, rotation = CameraAngle(axis) });
                    impacts.Emit(new AnimeParticle { shape = AnimeParticleShape.ShockDisc, position = at, ribbonStart = axis,
                        color = Hdr(Mix(Ice, Gold, .5f), 1.7f), size = .08f, endSize = .86f, life = .28f });
                    impacts.Emit(new AnimeParticle { shape = AnimeParticleShape.Ring, position = at, color = Hdr(Hot, 1.7f),
                        size = .05f, endSize = .74f, life = .25f });
                    Sparks(at, axis, Ice, sparks, 4.8f, 1.25f, true);
                    Sparks(at, -axis, Gold, sparks, 4.8f, 1.25f, true);
                    ImpactSmoke(at, Vector3.up * .4f, new Color(.85f, .92f, 1f, .34f), 4, .22f);
                    break;
                case DuelImpactKind.Block: GuardBurst(at, axis, Ice, false, density); break;
                case DuelImpactKind.Parry: GuardBurst(at, axis, Mint, true, density); break;
                case DuelImpactKind.Dodge: DodgeTrail(impact, density); break;
                case DuelImpactKind.Glancing:
                    Sparks(at, axis, new Color(.85f, .88f, .95f), Mathf.RoundToInt(9 * density), 2.8f, .95f, false);
                    break;
                case DuelImpactKind.GuardBreak: StrikeBurst(at, axis, Gold, 1.62f, density, true); break;
                default:
                    float heavy = impact.heavy ? 1.35f : 1f;
                    if (ultimate) heavy = 1.95f;
                    StrikeBurst(at, axis, ultimate ? impact.color : PlayerColor(impact.contact.attacker),
                        heavy, density, impact.heavy || ultimate || impact.contact.critical);
                    break;
            }
            if (screen != null && strength > 0)
            {
                if (ultimate) screen.Kick(.35f, .22f, .012f, .05f, .45f);
                else if (impact.kind == DuelImpactKind.GuardBreak) screen.Kick(.14f, .13f, .010f, .028f, .32f, new Color(1, .95f, .8f));
                else if (impact.kind == DuelImpactKind.Parry) screen.Kick(.08f, .08f, .006f, .018f, .22f, new Color(.78f, 1f, .92f));
                else if (impact.heavy && impact.kind == DuelImpactKind.Hit) screen.Kick(0, 0, .004f * strength, .014f * strength, .20f);
                screen.NotifyWorldImpact(at, impact.heavy || ultimate || impact.kind == DuelImpactKind.GuardBreak || impact.kind == DuelImpactKind.Parry
                    ? (ultimate ? 1.4f : 1f) : 0f);
            }
        }

        // Three-stage anime impact choreography:
        // 0-frame blazing star core -> 1..3-frame 3D shock disc & layered rays -> 4..12-frame floor-bouncing sparks & lingering smoke.
        void StrikeBurst(Vector3 at, Vector3 axis, Color accent, float scale, float density, bool heavy)
        {
            float angle = CameraAngle(axis) + impacts.Range(-.22f, .22f);
            // Stage 0: 0-frame contact flash core
            impacts.Emit(new AnimeParticle {
                shape = AnimeParticleShape.SlashCross, position = at, rotation = angle,
                color = Hdr(Mix(accent, Hot, .58f), heavy ? 2.15f : 1.75f),
                size = (heavy ? .28f : .19f) * scale, endSize = (heavy ? .52f : .34f) * scale, life = heavy ? .18f : .13f
            });
            impacts.Emit(new AnimeParticle {
                shape = AnimeParticleShape.Glow, position = at,
                color = Hdr(Mix(accent, Hot, .72f), 1.85f),
                size = (heavy ? .20f : .13f) * scale, endSize = .02f, life = .14f
            });
            if (heavy)
            {
                impacts.Emit(new AnimeParticle {
                    shape = AnimeParticleShape.Burst, position = at, rotation = angle * .5f,
                    color = Hdr(Mix(accent, Hot, .40f), 1.65f),
                    size = .07f * scale, endSize = .50f * scale, life = .24f
                });
            }

            // Stage 1: 3D directional shockwave disc + camera ring + layered streaks & shards
            impacts.Emit(new AnimeParticle {
                shape = AnimeParticleShape.ShockDisc, position = at,
                ribbonStart = (axis + Vector3.up * .12f).normalized, rotation = impacts.Range(0, 6.28f),
                color = Hdr(Mix(accent, Hot, .32f), heavy ? 1.6f : 1.3f),
                size = .05f, endSize = (heavy ? .58f : .38f) * scale, life = heavy ? .30f : .22f
            });
            impacts.Emit(new AnimeParticle {
                shape = AnimeParticleShape.Ring, position = at, color = Mix(accent, Hot, .30f),
                size = .04f, endSize = (heavy ? .48f : .32f) * scale, life = heavy ? .32f : .24f
            });

            int rayCount = Mathf.RoundToInt((heavy ? 14 : 8) * density);
            Sparks(at, axis, accent, rayCount, (heavy ? 3.6f : 2.9f) * scale, scale * .88f, heavy);

            // Stage 2: Lingering directional combat smoke puff on heavy strikes
            if (heavy && ambient != null)
            {
                Color smoke = Mix(accent, new Color(.78f, .82f, .90f), .68f);
                smoke.a = .30f;
                ImpactSmoke(at, axis * .85f + Vector3.up * .32f, smoke, Mathf.RoundToInt(4 * density), .18f * scale);
            }
        }

        void Sparks(Vector3 at, Vector3 axis, Color accent, int count, float speed, float scale, bool floorSparks)
        {
            for (int i = 0; i < count; i++)
            {
                bool shard = i % 4 == 0;
                bool backSplash = i % 5 == 0;
                Vector3 dir = ((backSplash ? -axis * .65f : axis * 1.35f) + impacts.OnSphere() * 1.18f + Vector3.up * .38f).normalized;
                Vector3 v = dir * (speed * impacts.Range(.55f, 1.35f));
                impacts.Emit(new AnimeParticle {
                    shape = shard ? AnimeParticleShape.Shard : AnimeParticleShape.Streak,
                    position = at, velocity = v,
                    color = Hdr(Mix(accent, Hot, impacts.Range(.32f, .82f)), shard ? 1.55f : 1.7f),
                    size = (shard ? impacts.Range(.020f, .034f) : impacts.Range(.006f, .012f)) * scale,
                    endSize = shard ? .003f : .002f,
                    life = impacts.Range(.20f, .44f), stretch = shard ? 0 : .038f,
                    drag = 2.5f, gravity = 4.6f, rotation = impacts.Range(0, 6.28f), spin = shard ? impacts.Range(-9f, 9f) : 0
                });
            }
            if (!floorSparks || ambient == null) return;
            int physical = Mathf.Clamp(count / 2 + 2, 4, 12);
            for (int i = 0; i < physical; i++)
            {
                Vector3 dir = (axis * 1.05f + ambient.OnSphere() * .95f + Vector3.up * .55f).normalized;
                Vector3 v = dir * (speed * ambient.Range(.75f, 1.45f));
                bool emberShard = i % 3 == 0;
                ambient.Emit(new AnimeParticle {
                    shape = emberShard ? AnimeParticleShape.Shard : AnimeParticleShape.Streak,
                    position = at, velocity = v,
                    color = Hdr(Mix(accent, Hot, ambient.Range(.45f, .88f)), 1.75f),
                    size = (emberShard ? ambient.Range(.016f, .026f) : ambient.Range(.006f, .010f)) * Mathf.Min(scale, 1.35f),
                    endSize = .002f, life = ambient.Range(.48f, .86f),
                    stretch = emberShard ? 0 : .028f, drag = 1.45f, gravity = 9.4f, bounce = .52f,
                    rotation = ambient.Range(0, 6.28f), spin = emberShard ? ambient.Range(-11f, 11f) : 0
                });
            }
        }

        void ImpactSmoke(Vector3 at, Vector3 drift, Color tint, int puffs, float radius)
        {
            if (ambient == null) return;
            for (int i = 0; i < puffs; i++)
            {
                Vector3 offset = ambient.InsideSphere() * (radius * .55f);
                ambient.Emit(new AnimeParticle {
                    shape = AnimeParticleShape.Puff, position = at + offset,
                    velocity = drift * ambient.Range(.45f, 1.05f) + ambient.InsideSphere() * .42f,
                    color = tint, fadeIn = .045f,
                    size = radius * ambient.Range(.55f, .85f), endSize = radius * ambient.Range(1.45f, 2.15f),
                    life = ambient.Range(.42f, .68f), drag = 3.4f, turbulence = .35f,
                    rotation = ambient.Range(0, 6.28f), spin = ambient.Range(-1.2f, 1.2f)
                });
            }
        }

        void GuardBurst(Vector3 at, Vector3 axis, Color accent, bool parry, float density)
        {
            // Cup the incoming strike. The church and underground cameras see opposite sides of the duel.
            float rotation = CameraAngle(-axis);
            Vector3 center = at + axis * .08f;
            impacts.Emit(new AnimeParticle { shape = AnimeParticleShape.GuardArc, position = center, rotation = rotation,
                color = accent, size = .18f, endSize = parry ? .64f : .46f, life = parry ? .36f : .28f });
            impacts.Emit(new AnimeParticle { shape = AnimeParticleShape.ShockDisc, position = center, ribbonStart = axis,
                color = Hdr(Mix(accent, Hot, .35f), parry ? 1.65f : 1.25f), size = .12f, endSize = parry ? .62f : .40f, life = .24f });
            impacts.Emit(new AnimeParticle { shape = AnimeParticleShape.Ring, position = at, color = Mix(accent, Hot, .25f),
                size = parry ? .36f : .24f, endSize = .05f, life = .20f });
            if (parry)
            {
                impacts.Emit(new AnimeParticle { shape = AnimeParticleShape.SlashCross, position = at, rotation = rotation,
                    color = Hdr(Mix(accent, Hot, .65f), 2.1f), size = .26f, endSize = .48f, life = .16f });
                impacts.Emit(new AnimeParticle { shape = AnimeParticleShape.GuardArc, position = center, rotation = rotation + Mathf.PI,
                    velocity = axis * .72f, drag = 2, color = Mix(accent, Hot, .35f),
                    size = .15f, endSize = .48f, life = .29f });
                impacts.Emit(new AnimeParticle { shape = AnimeParticleShape.Shard, position = at, color = Hdr(Mix(accent, Hot, .5f), 1.7f),
                    size = .17f, endSize = .02f, life = .32f, rotation = .3f });
            }
            int count = Mathf.RoundToInt((parry ? 18 : 11) * density);
            for (int i = 0; i < count; i++)
            {
                Vector3 v = (-axis * .75f + impacts.OnSphere() * 1.45f + Vector3.up * .42f) * impacts.Range(1.3f, 2.7f);
                bool shard = i % 3 == 0;
                impacts.Emit(new AnimeParticle { shape = shard ? AnimeParticleShape.Shard : AnimeParticleShape.Streak,
                    position = at, velocity = v, color = Hdr(Mix(accent, Hot, impacts.Range(.2f, .65f)), 1.6f),
                    size = shard ? impacts.Range(.025f, .042f) : impacts.Range(.005f, .010f), endSize = 0,
                    life = impacts.Range(.22f, .42f), stretch = shard ? 0 : .032f, drag = 2.8f, gravity = 2.8f,
                    spin = shard ? impacts.Range(-8f, 8f) : 0 });
            }
            if (ambient != null)
            {
                int floorSparks = Mathf.RoundToInt((parry ? 9 : 5) * density);
                for (int i = 0; i < floorSparks; i++)
                {
                    Vector3 v = (-axis * .9f + ambient.OnSphere() * 1.1f + Vector3.up * .5f) * ambient.Range(2.1f, 3.8f);
                    ambient.Emit(new AnimeParticle { shape = AnimeParticleShape.Streak, position = at, velocity = v,
                        color = Hdr(Mix(accent, Hot, .55f), 1.65f), size = .007f, endSize = .002f,
                        life = ambient.Range(.45f, .78f), stretch = .025f, drag = 1.5f, gravity = 9.2f, bounce = .54f });
                }
            }
        }

        void DodgeTrail(DuelImpact impact, float density)
        {
            int defender = impact.contact.defender;
            if (demo?.Actors == null || defender < 0 || defender > 1) return;
            var bones = demo.Actors[defender].Bones;
            int count = Mathf.RoundToInt(26 * density);
            for (int i = 0; i < count; i++)
            {
                Vector3 from = bones[Mathf.Clamp(impacts.Random01() < .5f ? 2 : (int)impacts.Range(0, 19), 0, 18)].position;
                impacts.Emit(new AnimeParticle { shape = i % 3 == 0 ? AnimeParticleShape.Shard : AnimeParticleShape.Glow,
                    position = from + impacts.InsideSphere() * .13f, velocity = impacts.InsideSphere() * .45f + Vector3.up * .34f,
                    color = Hdr(new Color(.62f, 1f, 1f), 1.45f), size = i % 3 == 0 ? .042f : .032f, endSize = 0,
                    life = impacts.Range(.35f, .62f), drag = 2f, spin = impacts.Range(-5f, 5f) });
            }
        }

        /// <summary>Converging palm-charge sparks and orbiting plasma motes for live hand-tracked energy orbs.</summary>
        internal void EmitPalmCharge(int player, Vector3 leftPalm, Vector3 rightPalm, Vector3 center, float radius)
        {
            if (!Enabled || ambient == null || (uint)player >= 2) return;
            float dt = Mathf.Min(Time.unscaledDeltaTime, .05f);
            float charge = Mathf.Clamp01(radius / .24f);
            palmClock[player] += dt * Mathf.Lerp(26f, 68f, charge);
            Color tint = player == 0 ? new Color(1f, .24f, .62f) : new Color(.20f, .84f, 1f);
            while (palmClock[player] >= 1f)
            {
                palmClock[player] -= 1f;
                Vector3 palm = ambient.Random01() < .5f ? leftPalm : rightPalm;
                Vector3 start = palm + ambient.InsideSphere() * .055f;
                Vector3 toCenter = center - start;
                float life = ambient.Range(.16f, .26f);
                ambient.Emit(new AnimeParticle {
                    shape = ambient.Random01() < .35f ? AnimeParticleShape.Shard : AnimeParticleShape.Streak,
                    position = start, velocity = toCenter / Mathf.Max(.08f, life) + ambient.InsideSphere() * .22f,
                    color = Hdr(Mix(tint, Hot, ambient.Range(.30f, .75f)), 1.75f),
                    size = ambient.Range(.007f, .014f) * (.8f + .6f * charge), endSize = .002f,
                    life = life, stretch = .022f, drag = 1.2f
                });
                if (ambient.Random01() < .45f)
                {
                    Vector3 orbitAxis = ambient.OnSphere();
                    Vector3 radial = orbitAxis * (radius * ambient.Range(1.05f, 1.45f));
                    Vector3 tangent = Vector3.Cross(Vector3.up, orbitAxis).normalized * (1.2f + 1.8f * charge);
                    ambient.Emit(new AnimeParticle {
                        shape = AnimeParticleShape.Glow, position = center + radial, velocity = tangent - radial * 2.4f,
                        color = Hdr(Mix(tint, Hot, .5f), 1.55f), size = .022f + .018f * charge, endSize = .003f,
                        life = .24f, drag = 2.2f
                    });
                }
            }
        }

        /// <summary>Spiral wake particles behind a launched palm energy wave or continuous crystal projectile.</summary>
        internal void EmitWaveWake(int owner, Vector3 position, Vector3 velocity, float radius, bool continuous)
        {
            if (!Enabled || ambient == null || velocity.sqrMagnitude < 1e-4f) return;
            if (ambient.Random01() > (continuous ? .65f : .92f)) return;
            Color tint = owner == 0 ? new Color(1f, .22f, .60f) : new Color(.18f, .84f, 1f);
            Vector3 forward = velocity.normalized;
            Vector3 up = Mathf.Abs(forward.y) < .9f ? Vector3.up : Vector3.right;
            Vector3 right = Vector3.Cross(up, forward).normalized;
            Vector3 binormal = Vector3.Cross(forward, right);
            float phase = Time.unscaledTime * 19f + ambient.Random01() * 1.4f;
            Vector3 ringOffset = (right * Mathf.Cos(phase) + binormal * Mathf.Sin(phase)) * (radius * .88f);
            Vector3 swirl = (-right * Mathf.Sin(phase) + binormal * Mathf.Cos(phase)) * 1.15f - forward * .85f;
            ambient.Emit(new AnimeParticle {
                shape = continuous ? AnimeParticleShape.Shard : AnimeParticleShape.Streak,
                position = position - forward * (radius * .35f) + ringOffset,
                velocity = swirl, color = Hdr(Mix(tint, Hot, .45f), 1.7f),
                size = continuous ? .022f : .011f, endSize = .002f,
                life = ambient.Range(.22f, .38f), stretch = continuous ? 0 : .026f, drag = 2.4f,
                spin = continuous ? ambient.Range(-8f, 8f) : 0
            });
        }

        // ---------------------------------------------------------------- per frame

        void LateUpdate()
        {
            if (!initialized || demo == null || !demo.Ready) return;
            string activeStage = demo.SelectedStageId;
            if (activeStage != stage) { stage = activeStage; ambientPrewarmed = false; }
            bool visible = Enabled && !demo.SelectionOpen;
            if (!visible && impacts.Visible) impacts.Clear();
            ambient.Visible = impacts.Visible = visible;
            float dt = Mathf.Min(Time.unscaledDeltaTime, .05f);
            var frame = demo.CurrentFrame;
            bool active = !demo.IntroLocked && !demo.SelectionOpen &&
                (demo.LiveMode ? !demo.LivePaused && (frame?.roundState == "fighting" || frame?.roundState == "ready") : demo.playing);
            Vector3 wind = stage == "cloud" ? new Vector3(.75f, .04f, .18f) :
                stage == "underground" ? new Vector3(-.32f, 0, -.12f) :
                stage == "dohyo" ? new Vector3(.18f, .02f, -.08f) : Vector3.zero;
            // The newest ribbon endpoint is the current pose and must be drawn at age zero.
            if (visible) impacts.Simulate(dt, wind);
            if (demo.Actors != null && demo.Actors.Length == 2 && demo.Actors[0] != null && demo.Actors[1] != null)
                SwingTrails(active, dt, visible);
            if (!visible) return;
            UpdateAmbientField(dt);
            if (demo.Actors != null && demo.Actors.Length == 2 && demo.Actors[0] != null && demo.Actors[1] != null)
            {
                UpdateFighterAuras(frame, active, dt);
                FootDust(active, dt);
                Finish(frame);
            }
            ambient.Simulate(dt, wind);
            ambient.Upload();
            impacts.Upload();
        }

        void UpdateAmbientField(float dt)
        {
            if (ambient == null) return;
            if (!ambientPrewarmed)
            {
                ambientPrewarmed = true;
                int prewarmCount = stage == "underground" ? 160 : stage == "cloud" ? 135 : 120;
                for (int i = 0; i < prewarmCount; i++) EmitStageMote(prewarm: true);
                for (int i = 0; i < 22; i++) EmitStageMist(prewarm: true);
            }
            float moteRate = stage == "underground" ? 56f : stage == "cloud" ? 38f : 30f;
            ambientClock += dt * moteRate;
            while (ambientClock >= 1f)
            {
                ambientClock -= 1f;
                if (ambient.Count < ambient.Capacity - 240) EmitStageMote(prewarm: false);
            }
            float mistRate = stage == "cloud" ? 7.5f : (stage == "underground" || stage == "dohyo") ? 5.2f : 2.6f;
            mistClock += dt * mistRate;
            while (mistClock >= 1f)
            {
                mistClock -= 1f;
                if (ambient.Count < ambient.Capacity - 240) EmitStageMist(prewarm: false);
            }
        }

        void EmitStageMote(bool prewarm)
        {
            switch (stage)
            {
                case "saint-maurice":
                {
                    bool ember = ambient.Random01() < .68f;
                    float life = ember ? ambient.Range(3.2f, 5.6f) : ambient.Range(4.0f, 6.8f);
                    float y = prewarm ? ambient.Range(.08f, 4.4f) : ambient.Range(.04f, .65f);
                    Vector3 pos = new Vector3(ambient.Range(-5.8f, 5.8f), y, ambient.Range(-4.8f, 5.2f));
                    Color c = ember
                        ? Hdr(Color.Lerp(new Color(1f, .44f, .12f, .88f), new Color(1f, .84f, .38f, .92f), ambient.Random01()), 1.45f)
                        : new Color(1f, .93f, .78f, .36f);
                    ambient.Emit(new AnimeParticle {
                        shape = ember && ambient.Random01() < .42f ? AnimeParticleShape.Shard : AnimeParticleShape.Glow,
                        position = pos,
                        velocity = new Vector3(ambient.Range(-.16f, .16f), ember ? ambient.Range(.38f, .92f) : ambient.Range(.06f, .24f), ambient.Range(-.16f, .16f)),
                        color = c, size = ember ? ambient.Range(.016f, .032f) : ambient.Range(.022f, .038f),
                        endSize = .004f, life = life, fadeIn = .45f, turbulence = ember ? .82f : .32f,
                        drag = .35f, rotation = ambient.Range(0, 6.28f), spin = ambient.Range(-3.2f, 3.2f),
                        age = prewarm ? ambient.Range(0, life * .92f) : 0
                    });
                    break;
                }
                case "cloud":
                {
                    float life = ambient.Range(2.6f, 4.6f);
                    Vector3 pos = new Vector3(prewarm ? ambient.Range(-6.5f, 6.5f) : ambient.Range(-6.8f, -3.2f),
                        ambient.Range(.12f, 3.8f), ambient.Range(-4.5f, 4.8f));
                    bool goldStar = ambient.Random01() < .45f;
                    Color c = goldStar ? Hdr(new Color(1f, .88f, .56f, .82f), 1.35f) : Hdr(new Color(.68f, .90f, 1f, .76f), 1.3f);
                    ambient.Emit(new AnimeParticle {
                        shape = ambient.Random01() < .38f ? AnimeParticleShape.Shard : AnimeParticleShape.Glow,
                        position = pos, velocity = new Vector3(ambient.Range(.95f, 2.1f), ambient.Range(-.08f, .22f), ambient.Range(-.25f, .35f)),
                        color = c, size = ambient.Range(.015f, .028f), endSize = .003f,
                        life = life, fadeIn = .35f, turbulence = .68f, drag = .18f,
                        rotation = ambient.Range(0, 6.28f), spin = ambient.Range(-4f, 4f),
                        age = prewarm ? ambient.Range(0, life * .92f) : 0
                    });
                    break;
                }
                case "dohyo":
                {
                    float life = ambient.Range(3.4f, 6.0f);
                    Vector3 pos = new Vector3(ambient.Range(-5.6f, 5.6f), ambient.Range(.12f, 3.2f), ambient.Range(-4.2f, 5.5f));
                    bool lantern = ambient.Random01() < .62f;
                    Color c = lantern
                        ? Hdr(Color.Lerp(new Color(1f, .52f, .24f, .78f), new Color(1f, .82f, .46f, .82f), ambient.Random01()), 1.35f)
                        : new Color(.74f, .82f, 1f, .42f);
                    ambient.Emit(new AnimeParticle {
                        shape = AnimeParticleShape.Glow, position = pos,
                        velocity = new Vector3(ambient.Range(-.15f, .22f), ambient.Range(.08f, .34f), ambient.Range(-.15f, .15f)),
                        color = c, size = ambient.Range(.018f, .034f), endSize = .005f,
                        life = life, fadeIn = .55f, turbulence = .58f, drag = .4f,
                        age = prewarm ? ambient.Range(0, life * .92f) : 0
                    });
                    break;
                }
                case "orrery":
                {
                    float life = ambient.Range(3.8f, 6.4f);
                    float angle = ambient.Range(0, 6.2832f), radius = ambient.Range(.8f, 5.4f);
                    Vector3 pos = new Vector3(Mathf.Cos(angle) * radius, ambient.Range(.18f, 4.2f), Mathf.Sin(angle) * radius);
                    Vector3 tangent = new Vector3(-Mathf.Sin(angle), .14f, Mathf.Cos(angle)) * ambient.Range(.22f, .52f);
                    bool astralGold = ambient.Random01() < .58f;
                    Color c = astralGold
                        ? Hdr(new Color(1f, .84f, .44f, .82f), 1.4f)
                        : Hdr(new Color(.52f, .76f, 1f, .72f), 1.35f);
                    ambient.Emit(new AnimeParticle {
                        shape = astralGold && ambient.Random01() < .45f ? AnimeParticleShape.Shard : AnimeParticleShape.Glow,
                        position = pos, velocity = tangent, color = c,
                        size = ambient.Range(.015f, .030f), endSize = .004f,
                        life = life, fadeIn = .5f, turbulence = .44f, drag = .22f,
                        rotation = ambient.Range(0, 6.28f), spin = ambient.Range(-2.5f, 2.5f),
                        age = prewarm ? ambient.Range(0, life * .92f) : 0
                    });
                    break;
                }
                default: // underground (Night Quay)
                {
                    if (ambient.Random01() < .74f)
                    {
                        float life = ambient.Range(.62f, .96f);
                        float topY = prewarm ? ambient.Range(.2f, 5.2f) : ambient.Range(4.2f, 5.6f);
                        Vector3 pos = new Vector3(ambient.Range(-6.2f, 6.8f), topY, ambient.Range(-3.8f, 5.4f));
                        ambient.Emit(new AnimeParticle {
                            shape = AnimeParticleShape.Streak, position = pos,
                            velocity = new Vector3(ambient.Range(-1.15f, -.65f), ambient.Range(-8.6f, -6.4f), ambient.Range(-.35f, .15f)),
                            color = new Color(.62f, .80f, .96f, ambient.Range(.20f, .36f)),
                            size = .0045f, endSize = .0025f, life = life, stretch = .026f, bounce = .22f, gravity = 2.5f,
                            age = prewarm ? ambient.Range(0, life * .85f) : 0
                        });
                    }
                    else
                    {
                        float life = ambient.Range(3.2f, 5.4f);
                        int side = ambient.Random01() < .5f ? 0 : 1;
                        Color neon = Mix(PlayerColor(side), Hot, .28f);
                        neon.a = .58f;
                        Vector3 pos = new Vector3(ambient.Range(-5.4f, 5.4f), ambient.Range(.15f, 3.0f), ambient.Range(-3.4f, 3.8f));
                        ambient.Emit(new AnimeParticle {
                            shape = AnimeParticleShape.Glow, position = pos,
                            velocity = new Vector3(ambient.Range(-.2f, .2f), ambient.Range(.08f, .28f), ambient.Range(-.15f, .15f)),
                            color = Hdr(neon, 1.25f), size = ambient.Range(.016f, .028f), endSize = .004f,
                            life = life, fadeIn = .45f, turbulence = .52f, drag = .35f,
                            age = prewarm ? ambient.Range(0, life * .92f) : 0
                        });
                    }
                    break;
                }
            }
        }

        void EmitStageMist(bool prewarm)
        {
            float life = stage == "cloud" ? ambient.Range(3.0f, 4.8f) : ambient.Range(4.2f, 6.8f);
            Color mistColor;
            Vector3 pos, vel;
            float startSize, endSize;
            if (stage == "cloud")
            {
                mistColor = new Color(.90f, .95f, 1f, .14f);
                pos = new Vector3(prewarm ? ambient.Range(-6f, 6f) : -6.2f, ambient.Range(-.15f, 1.15f), ambient.Range(-4.2f, 4.6f));
                vel = new Vector3(ambient.Range(1.2f, 2.2f), ambient.Range(-.04f, .08f), ambient.Range(-.18f, .22f));
                startSize = ambient.Range(.26f, .44f); endSize = startSize * 1.45f;
            }
            else if (stage == "saint-maurice" || stage == "orrery")
            {
                mistColor = stage == "saint-maurice" ? new Color(.84f, .76f, .68f, .09f) : new Color(.46f, .56f, .74f, .10f);
                pos = new Vector3(ambient.Range(-4.8f, 4.8f), ambient.Range(.08f, .75f), ambient.Range(-3.8f, 4.2f));
                vel = new Vector3(ambient.Range(-.18f, .18f), ambient.Range(.02f, .09f), ambient.Range(-.14f, .14f));
                startSize = ambient.Range(.28f, .46f); endSize = startSize * 1.35f;
            }
            else
            {
                mistColor = stage == "dohyo" ? new Color(.64f, .58f, .76f, .13f) : new Color(.44f, .58f, .74f, .13f);
                pos = new Vector3(ambient.Range(-5.6f, 5.6f), ambient.Range(.06f, .52f), ambient.Range(-3.8f, 4.6f));
                vel = new Vector3(ambient.Range(-.35f, .35f), ambient.Range(.01f, .06f), ambient.Range(-.16f, .16f));
                startSize = ambient.Range(.32f, .54f); endSize = startSize * 1.38f;
            }
            ambient.Emit(new AnimeParticle {
                shape = AnimeParticleShape.Puff, position = pos, velocity = vel, color = mistColor,
                size = startSize, endSize = endSize, life = life, fadeIn = .75f, turbulence = .18f, drag = .12f,
                age = prewarm ? ambient.Range(0, life * .90f) : 0
            });
        }

        void UpdateFighterAuras(DuelFrame frame, bool active, float dt)
        {
            if (!active || frame == null || frame.power == null || ambient == null) return;
            for (int p = 0; p < 2; p++)
            {
                bool ready = frame.power.Length > p && frame.power[p] >= LiveCombat.FullPower &&
                    (frame.ultimateUsed == null || frame.ultimateUsed.Length <= p || !frame.ultimateUsed[p]) &&
                    (frame.ultimateCooldown == null || frame.ultimateCooldown.Length <= p || frame.ultimateCooldown[p] <= 0) &&
                    frame.roundState == "fighting";
                if (!ready) { auraClock[p] = 0; continue; }
                auraClock[p] += dt * 34f;
                var bones = demo.Actors[p].Bones;
                if (bones == null || bones.Length < 11) continue;
                Color team = PlayerColor(p);
                while (auraClock[p] >= 1f)
                {
                    auraClock[p] -= 1f;
                    int anchorIndex = ambient.Random01() < .45f ? 2 : (ambient.Random01() < .5f ? 5 : 8);
                    var anchor = bones[anchorIndex];
                    if (anchor == null) continue;
                    Vector3 spawn = anchor.position + new Vector3(ambient.Range(-.24f, .24f), ambient.Range(-.22f, .18f), ambient.Range(-.24f, .24f));
                    bool streak = ambient.Random01() < .55f;
                    ambient.Emit(new AnimeParticle {
                        shape = streak ? AnimeParticleShape.Streak : AnimeParticleShape.Shard,
                        position = spawn,
                        velocity = new Vector3(ambient.Range(-.25f, .25f), ambient.Range(1.35f, 2.45f), ambient.Range(-.25f, .25f)),
                        color = Hdr(Mix(team, Gold, ambient.Range(.35f, .78f)), 1.65f),
                        size = streak ? .008f : .022f, endSize = .002f,
                        life = ambient.Range(.28f, .48f), stretch = streak ? .026f : 0,
                        turbulence = .9f, drag = 1.8f, spin = ambient.Range(-6f, 6f)
                    });
                }
            }
        }

        void SwingTrails(bool active, float dt, bool visuals)
        {
            if (!active || dt <= 1e-4f)
            {
                Array.Clear(limbKnown, 0, limbKnown.Length);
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
                    float threshold = l >= 2 ? 2.30f : 2.50f;
                    if (dist > .65f || speed < threshold)
                    {
                        swingClock[p, l] = 0;
                        ribbonTangent[p, l] = Vector3.zero;
                        continue;
                    }

                    float intensity = Mathf.InverseLerp(threshold, 7.2f, speed);
                    if (!visuals || trailGain <= 0)
                    {
                        swingClock[p, l] = 0;
                        ribbonTangent[p, l] = Vector3.zero;
                        continue;
                    }
                    Vector3 prevTangent = ribbonTangent[p, l];
                    bool continuous = Vector3.Dot(delta, prevTangent) > 0;
                    Vector3 m0 = continuous ? prevTangent : delta;
                    Vector3 m1 = delta;
                    int steps = continuous && dist > .045f ? Mathf.Clamp(Mathf.CeilToInt(dist / .052f), 2, 4) : 1;
                    float subDt = dt / steps;
                    float baseWidth = (l >= 2 ? .042f : .030f) * Mathf.Lerp(.78f, 1.24f, intensity);
                    Color pigment = Mix(accent, Hot, .14f + .22f * intensity);
                    pigment.a = Mathf.Clamp01((.52f + .36f * intensity) * trailGain);
                    Color coreColor = Hdr(Mix(accent, Hot, .76f), 1.45f);
                    coreColor.a = Mathf.Clamp01(.68f * intensity * trailGain);

                    Vector3 subPrev = previous;
                    Vector3 subPrevTan = continuous ? prevTangent / steps : Vector3.zero;
                    for (int s = 1; s <= steps; s++)
                    {
                        float u = s / (float)steps;
                        Vector3 subPos = steps == 1 ? current : Hermite(previous, m0, current, m1, u);
                        float subAge = (steps - s) * subDt;
                        impacts.Emit(new AnimeParticle
                        {
                            shape = AnimeParticleShape.Ribbon, position = subPos, ribbonStart = subPrev,
                            ribbonStartTangent = subPrevTan, ribbonSampleTime = subDt,
                            size = baseWidth, life = .165f, color = pigment, age = subAge
                        });
                        if (intensity > .42f)
                        {
                            impacts.Emit(new AnimeParticle
                            {
                                shape = AnimeParticleShape.Ribbon, position = subPos, ribbonStart = subPrev,
                                ribbonStartTangent = subPrevTan, ribbonSampleTime = subDt,
                                size = baseWidth * .38f, life = .115f, color = coreColor, age = subAge
                            });
                        }
                        subPrevTan = subPos - subPrev;
                        subPrev = subPos;
                    }
                    ribbonTangent[p, l] = delta;

                    // Low-altitude high-speed kick sweeps stir ground air dust.
                    if (l >= 2 && intensity > .55f && current.y < .42f && ambient != null && ambient.Random01() < .45f)
                    {
                        Vector3 groundAt = new Vector3(current.x, .035f, current.z);
                        ambient.Emit(new AnimeParticle {
                            shape = AnimeParticleShape.Puff, position = groundAt,
                            velocity = delta.normalized * .95f + Vector3.up * .22f,
                            color = new Color(.78f, .82f, .88f, .24f),
                            size = .045f, endSize = .15f, life = .38f, drag = 3.8f
                        });
                    }

                    swingClock[p, l] += dt * Mathf.Lerp(0, 28, intensity);
                    while (swingClock[p, l] >= 1)
                    {
                        swingClock[p, l] -= 1;
                        impacts.Emit(new AnimeParticle {
                            shape = AnimeParticleShape.Shard, position = Vector3.Lerp(previous, current, impacts.Random01()),
                            velocity = delta.normalized * .62f + impacts.InsideSphere() * .42f,
                            color = Hdr(Mix(accent, Hot, .48f), 1.35f), size = impacts.Range(.018f, .032f), endSize = 0,
                            life = impacts.Range(.18f, .32f), drag = 2.5f, rotation = impacts.Range(-.5f, .5f),
                            spin = impacts.Range(-6f, 6f)
                        });
                    }
                }
            }
        }

        static Vector3 Hermite(Vector3 p0, Vector3 m0, Vector3 p1, Vector3 m1, float t)
        {
            float t2 = t * t, t3 = t2 * t;
            return (2 * t3 - 3 * t2 + 1) * p0 + (t3 - 2 * t2 + t) * m0 + (-2 * t3 + 3 * t2) * p1 + (t3 - t2) * m1;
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
                        ambient.Emit(new AnimeParticle { shape = AnimeParticleShape.Shard, position = at + Vector3.up * .03f,
                            color = Hdr(PlayerColor(p), 1.2f), size = .05f, endSize = 0, life = .22f });
                        if (previous > .16f || speed < -1.4f)
                            art?.GroundImpact(at, PlayerColor(p), Mathf.Clamp01(Mathf.Max(previous * 2.2f, -speed * .32f)));
                    }
                }
        }

        void Finish(DuelFrame frame)
        {
            bool finished = demo.MatchFinished;
            if (!finished) { wasFinished = false; return; }
            if (!wasFinished)
            {
                wasFinished = true;
                int winner = frame?.matchWinner ?? -1;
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
        }
    }
}
