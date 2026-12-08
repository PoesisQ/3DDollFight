Shader "DollFight/AnimeParticle"
{
    // Camera-facing quads expanded on the GPU, so one particle batch is correct in
    // the arena camera and in every player-view camera at the same time.
    // Premultiplied blending lets additive light (alpha 0) and opaque-ish
    // petals or smoke (alpha > 0) share a single draw call.
    Properties
    {
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("Depth test", Float) = 4
        _Boost ("HDR boost for light shapes", Float) = 1.6
    }
    SubShader
    {
        Tags { "Queue"="Transparent+40" "RenderType"="Transparent" "IgnoreProjector"="True" "PreviewType"="Plane" "DisableBatching"="True" }
        Cull Off
        ZWrite Off
        ZTest [_ZTest]
        Blend One OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_local __ DOLLFIGHT_PARTICLE_BUFFER
            #pragma target 4.5 DOLLFIGHT_PARTICLE_BUFFER
            #include "UnityCG.cginc"

            float _Boost;

            struct Attributes
            {
                float4 vertex : POSITION;   // particle centre in world space
                float3 normal : NORMAL;     // world velocity, used by streaks
                float4 color : COLOR;       // rgb colour (may exceed 1), a = opacity
                float4 uv0 : TEXCOORD0;     // corner.xy, size, rotation
                float4 uv1 : TEXCOORD1;     // shape, stretch, age 0..1, seed
            };

            struct Varyings
            {
                float4 pos : SV_POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
                float4 data : TEXCOORD1;    // shape, age, seed, aspect
            };

            #if defined(DOLLFIGHT_PARTICLE_BUFFER)
            // Same six aligned float4s as AnimeParticleLayer.DrawParticle.
            struct DrawParticle
            {
                float4 positionAge, directionRotation, color, ribbonStartSize, lifeStyle, timing;
            };
            StructuredBuffer<DrawParticle> _DrawParticles;

            Attributes ParticleVertex(uint id)
            {
                DrawParticle p = _DrawParticles[id / 4];
                uint cornerId = id % 4;
                float2 corner = float2(cornerId == 1 || cornerId == 2 ? 1 : -1, cornerId >= 2 ? 1 : -1);
                float age = p.positionAge.w, life = p.lifeStyle.x;
                float t = saturate(age / life), shape = p.lifeStyle.w;
                bool ribbon = shape == 8, start = ribbon && corner.x < 0;
                bool wave = shape == 4 || shape == 9;

                Attributes v;
                v.vertex = float4(start ? p.ribbonStartSize.xyz : p.positionAge.xyz, 1);
                v.normal = ribbon && !start ? p.positionAge.xyz - p.ribbonStartSize.xyz : p.directionRotation.xyz;
                v.color = p.color;
                float size;
                if (ribbon)
                {
                    float remaining = saturate(1 - (age + (start ? p.timing.y : 0)) / life);
                    size = p.ribbonStartSize.w * remaining;
                    v.color.a *= remaining * remaining;
                }
                else
                {
                    size = lerp(p.ribbonStartSize.w, p.lifeStyle.y, wave ? 1 - (1 - t) * (1 - t) : t);
                    float fadeIn = p.timing.x > 0 ? saturate(age / p.timing.x) : 1;
                    v.color.a *= fadeIn * ((wave || shape == 7) ? 1 - t : 1 - t * t * t);
                }
                v.uv0 = float4(corner, size, p.directionRotation.w);
                v.uv1 = float4(shape, p.lifeStyle.z, t, p.timing.z);
                return v;
            }

            Varyings vert(uint vertexId : SV_VertexID)
            {
                Attributes v = ParticleVertex(vertexId);
            #else
            Varyings vert(Attributes v)
            {
            #endif
                Varyings o;
                float3 view = UnityObjectToViewPos(v.vertex.xyz);
                float2 corner = v.uv0.xy;
                float size = v.uv0.z;
                float stretch = v.uv1.y;
                float aspect = 1;
                if (v.uv1.x > 7.5 && v.uv1.x < 8.5) // pose ribbon endpoints are already in the mesh
                {
                    float3 tangent = mul((float3x3)UNITY_MATRIX_MV, v.normal);
                    // Perspective-projected tangent keeps the two sides joined as the camera tracks.
                    float2 axis = tangent.xy - view.xy * tangent.z / min(-1e-3, view.z);
                    float2 across = float2(-axis.y, axis.x) / max(length(axis), 1e-5);
                    view.xy += across * corner.y * size;
                }
                else if (stretch > 0)
                {
                    float3 velocity = mul((float3x3)UNITY_MATRIX_V, mul((float3x3)unity_ObjectToWorld, v.normal));
                    float speed = length(velocity.xy);
                    float2 axis = speed > 1e-5 ? velocity.xy / speed : float2(1, 0);
                    float2 across = float2(-axis.y, axis.x);
                    float along = size + stretch * speed;
                    view.xy += axis * corner.x * along + across * corner.y * size;
                    aspect = along / max(size, 1e-4);
                }
                else
                {
                    float s, c;
                    sincos(v.uv0.w, s, c);
                    view.xy += float2(corner.x * c - corner.y * s, corner.x * s + corner.y * c) * size;
                }
                o.pos = mul(UNITY_MATRIX_P, float4(view, 1));
                o.color = v.color;
                o.uv = corner;
                o.data = float4(v.uv1.x, v.uv1.z, v.uv1.w, aspect);
                return o;
            }

            // Shape ids match DollFight.AnimeParticleShape.
            float4 frag(Varyings i) : SV_Target
            {
                float2 p = i.uv;
                float shape = i.data.x, age = i.data.y, seed = i.data.z;
                float r = length(p);
                float light = 0;      // additive energy
                float cover = 0;      // alpha-blended coverage
                float3 tint = i.color.rgb;
                float3 hot = float3(1, .98, .92);

                if (shape < .5) // 0 soft glow
                {
                    float g = saturate(1 - r);
                    light = g * g * (1.4 - .4 * g);
                    tint = lerp(tint, hot, pow(g, 6) * .7);
                }
                else if (shape < 1.5) // 1 four-point anime sparkle
                {
                    float2 a = abs(p);
                    float spikeV = saturate(1 - a.x / (.13 * (1 - a.y) + 1e-3)) * saturate(1 - a.y);
                    float spikeH = saturate(1 - a.y / (.13 * (1 - a.x) + 1e-3)) * saturate(1 - a.x);
                    float core = pow(saturate(1 - r * 1.6), 3);
                    float halo = pow(saturate(1 - r), 3) * .35;
                    light = max(spikeV, spikeH) + core * 1.5 + halo;
                    tint = lerp(tint, hot, saturate(core * 1.4 + max(spikeV, spikeH) * .35));
                }
                else if (shape < 2.5) // 2 velocity streak / speed line
                {
                    float width = saturate(1 - abs(p.y));
                    float head = smoothstep(-1, .55, p.x) * (1 - smoothstep(.82, 1, p.x));
                    light = pow(width, 2.6) * head * 1.25;
                    tint = lerp(tint, hot, pow(width, 10) * head * .8);
                }
                else if (shape < 3.5) // 3 sakura petal, flutters by flipping across its spine
                {
                    float flip = abs(cos(age * 9.0 + seed * 6.2831));
                    float2 q = float2(p.x / max(.22, flip), p.y);
                    float body = (q.x * q.x) / (.52 * .52) + ((q.y + .08) * (q.y + .08)) / (.86 * .86);
                    float notch = step(.5, q.y) * step(abs(q.x), (q.y - .5) * .55);
                    float inside = (1 - smoothstep(.82, 1, body)) * (1 - notch);
                    cover = inside * .92;
                    float vein = 1 - saturate(abs(q.x) * 2.2);
                    tint = lerp(tint, float3(1, .97, .98), vein * .45 + (1 - flip) * .2);
                }
                else if (shape < 4.5) // 4 expanding shock ring
                {
                    float w = lerp(.16, .035, age);
                    light = exp(-pow((r - .82) / w, 2)) * 1.3 + pow(saturate(1 - r), 4) * .25 * (1 - age);
                }
                else if (shape < 5.5) // 5 diamond shard
                {
                    float d = abs(p.x) * 2.3 + abs(p.y);
                    float body = 1 - smoothstep(.78, 1, d);
                    float edge = smoothstep(.55, .95, d) * body;
                    light = body * .65 + edge * .9;
                    tint = lerp(tint, hot, pow(saturate(1 - d), 3) * .8);
                }
                else if (shape < 6.5) // 6 dust puff (alpha)
                {
                    float g = saturate(1 - r);
                    float lump = .82 + .18 * sin(atan2(p.y, p.x) * 5 + seed * 20);
                    cover = pow(g, 1.6) * lump * .55;
                }
                else if (shape < 7.5) // 7 spiky impact burst (manga hit spark)
                {
                    float angle = atan2(p.y, p.x);
                    float spikes = pow(abs(cos(angle * 3.5 + seed * 6.2831)), 5);
                    float spikes2 = pow(abs(cos(angle * 5.5 + seed * 11.0)), 9);
                    float edgeR = .34 + .5 * spikes + .16 * spikes2;
                    float inside = 1 - smoothstep(edgeR - .06, edgeR, r);
                    float rim = inside * smoothstep(edgeR - .22, edgeR - .04, r);
                    light = inside * .9 + rim * .6;
                    cover = inside * .35 * (1 - age);
                    tint = lerp(tint, hot, (1 - rim) * inside);
                }
                else if (shape < 8.5) // 8 inked motion ribbon with an off-centre glint
                {
                    float feather = max(.075, fwidth(p.y));
                    float body = 1 - smoothstep(.80 - feather, .80 + feather, abs(p.y));
                    float thread = 1 - smoothstep(.06, .06 + feather, abs(p.y - .28));
                    float alpha = body * i.color.a;
                    float3 ink = lerp(tint * .32, tint, smoothstep(-.72, .35, p.y));
                    return float4((ink + thread * hot * .9) * alpha, alpha * .84);
                }
                else // 9 foreshortened guard arc, bright rim on a translucent coloured shell
                {
                    float2 q = float2(1.85 * p.x, p.y);
                    float radial = length(q);
                    float facing = smoothstep(-.14, .41, q.x);
                    float aa = max(.012, fwidth(radial));
                    float edge = .86 - radial;
                    float shell = smoothstep(-aa, aa, edge) * exp(-max(edge, 0) * 9);
                    float rim = 1 - smoothstep(.018, .018 + aa, abs(edge - .035));
                    float echo = 1 - smoothstep(.008, .008 + aa, abs(edge - .19));
                    float alpha = facing * i.color.a;
                    float3 ink = tint * .36 * shell + lerp(tint, hot, .48) * rim * _Boost + tint * echo * .48;
                    return float4(ink * alpha, saturate((shell * .8 + echo * .24) * alpha));
                }

                float alpha = i.color.a;
                float3 rgb = tint * light * alpha * _Boost + tint * cover * alpha;
                return float4(rgb, saturate(cover * alpha));
            }
            ENDCG
        }
    }
}
