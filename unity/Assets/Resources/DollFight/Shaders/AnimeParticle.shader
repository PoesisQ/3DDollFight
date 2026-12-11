Shader "DollFight/AnimeParticle"
{
    // Camera-facing quads expanded on the GPU, so one particle batch is correct in
    // the arena camera and in every player-view camera at the same time.
    // Premultiplied blending lets additive light (alpha 0) and opaque-ish
    // dust or smoke (alpha > 0) share a single draw call.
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
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);

            struct Attributes
            {
                float4 vertex : POSITION;   // particle centre in world space
                float3 normal : NORMAL;     // world velocity (streaks) or 3D plane normal (shock disc)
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
                float4 projPos : TEXCOORD2;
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
                bool disc = shape > 2.5 && shape < 3.5;
                bool wave = disc || shape == 4 || shape == 9;

                Attributes v;
                v.vertex = float4(start ? p.ribbonStartSize.xyz : p.positionAge.xyz, 1);
                v.normal = disc ? p.ribbonStartSize.xyz : (ribbon && !start ? p.positionAge.xyz - p.ribbonStartSize.xyz : p.directionRotation.xyz);
                v.color = p.color;
                float size;
                if (ribbon)
                {
                    float remaining = saturate(1 - (age + (start ? p.timing.y : 0)) / life);
                    size = p.ribbonStartSize.w * (0.25 + 0.75 * remaining);
                    v.color.a *= remaining * remaining;
                }
                else
                {
                    size = lerp(p.ribbonStartSize.w, p.lifeStyle.y, wave ? 1 - (1 - t) * (1 - t) : t);
                    float fadeIn = p.timing.x > 0 ? saturate(age / p.timing.x) : 1;
                    v.color.a *= fadeIn * ((wave || shape == 7 || shape == 1) ? 1 - t : 1 - t * t * t);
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
                else if (v.uv1.x > 2.5 && v.uv1.x < 3.5) // 3D oriented shockwave disc perpendicular to strike axis
                {
                    float3 nVS = mul((float3x3)UNITY_MATRIX_V, mul((float3x3)unity_ObjectToWorld, v.normal));
                    float nLen = length(nVS);
                    nVS = nLen > 1e-4 ? nVS / nLen : float3(0, 0, 1);
                    float3 upRef = abs(nVS.y) < .92 ? float3(0, 1, 0) : float3(1, 0, 0);
                    float3 uVS = normalize(cross(upRef, nVS));
                    float3 wVS = cross(nVS, uVS);
                    float s, c;
                    sincos(v.uv0.w, s, c);
                    float2 rot = float2(corner.x * c - corner.y * s, corner.x * s + corner.y * c);
                    view += (uVS * rot.x + wVS * rot.y) * size;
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
                o.projPos = ComputeScreenPos(o.pos);
                o.projPos.z = -view.z;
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

                float softFade = 1;
                if (i.projPos.w > 1e-4 && shape > 5.5 && shape < 6.5)
                {
                    float rawDepth = SAMPLE_DEPTH_TEXTURE_PROJ(_CameraDepthTexture, UNITY_PROJ_COORD(i.projPos));
                    if (rawDepth > 1e-5 && rawDepth < .99999)
                    {
                        float sceneDepth = LinearEyeDepth(rawDepth);
                        softFade = saturate((sceneDepth - i.projPos.z) * 5.5);
                    }
                }

                if (shape < .5) // 0 soft glow
                {
                    float g = saturate(1 - r);
                    light = g * g * (1.45 - .45 * g);
                    tint = lerp(tint, hot, pow(g, 5) * .75);
                }
                else if (shape < 1.5) // 1 anime cross-slash impact star
                {
                    float spikeX = exp(-abs(p.y) * 18.0) * pow(saturate(1.0 - abs(p.x)), 1.3);
                    float spikeY = exp(-abs(p.x) * 22.0) * pow(saturate(1.0 - abs(p.y) * 1.35), 1.4);
                    float diag = exp(-abs(p.x - p.y) * 26.0) * saturate(1.0 - r * 1.25) * .45;
                    float core = pow(saturate(1.0 - r * 1.85), 2.2);
                    light = (spikeX * 1.55 + spikeY * 1.15 + diag + core * 1.75) * (1.0 - age * .65);
                    tint = lerp(tint, hot, saturate(core * 1.2 + spikeX * .72));
                }
                else if (shape < 2.5) // 2 velocity streak / speed line
                {
                    float width = saturate(1 - abs(p.y));
                    float head = smoothstep(-1, .52, p.x) * (1 - smoothstep(.80, 1, p.x));
                    light = pow(width, 2.4) * head * 1.35;
                    tint = lerp(tint, hot, pow(width, 8) * head * .85);
                }
                else if (shape < 3.5) // 3 3D oriented directional shockwave disc
                {
                    float aa = max(.018, fwidth(r));
                    float angle = atan2(p.y, p.x);
                    float spokes = .72 + .28 * sin(angle * 10.0 + seed * 31.0);
                    float outer = (1.0 - smoothstep(.022, .022 + aa, abs(r - .88))) * spokes;
                    float wake = (1.0 - smoothstep(.030, .030 + aa, abs(r - .64))) * .58;
                    float pressure = smoothstep(.90, .42, r) * smoothstep(.12, .52, r) * .22 * (1.0 - age);
                    light = outer * (1.15 - .65 * age) + wake * (1.0 - age) + pressure;
                    tint = lerp(tint, hot, outer * .68);
                }
                else if (shape < 4.5) // 4 hollow crystal wave
                {
                    float d = abs(p.x)+abs(p.y);
                    float aa=max(.014,fwidth(d));
                    float outer=1-smoothstep(.016,.016+aa,abs(d-.88));
                    float inner=1-smoothstep(.012,.012+aa,abs(d-.64));
                    light=inner*.68+outer*(1-age);
                    tint = lerp(tint, hot, outer * .42);
                }
                else if (shape < 5.5) // 5 diamond shard
                {
                    float d = abs(p.x) * 2.3 + abs(p.y);
                    float body = 1 - smoothstep(.78, 1, d);
                    float edge = smoothstep(.55, .95, d) * body;
                    light = body * .70 + edge * .95;
                    tint = lerp(tint, hot, pow(saturate(1 - d), 2.8) * .85);
                }
                else if (shape < 6.5) // 6 dust puff (soft alpha)
                {
                    float angle = atan2(p.y, p.x);
                    float g = saturate(1 - r);
                    float lump = .78 + .15 * sin(angle * 5 + seed * 20) + .09 * cos(angle * 8 - age * 3.5 + seed * 11);
                    cover = pow(g, 1.55) * lump * .58 * softFade;
                }
                else if (shape < 7.5) // 7 opening double diamond at the impact point
                {
                    float d=abs(p.x)+abs(p.y);
                    float aa=max(.015,fwidth(d));
                    light=(1-smoothstep(.025,.025+aa,abs(d-.89)))*(1-age)
                        +(1-smoothstep(.018,.018+aa,abs(d-.58)))*.88;
                    tint = lerp(tint, hot, .45 * (1 - age));
                }
                else if (shape < 8.5) // 8 multi-layered anime motion blade ribbon
                {
                    float feather = max(.065, fwidth(p.y));
                    float body = 1 - smoothstep(.82 - feather, .82 + feather, abs(p.y));
                    float crest = 1 - smoothstep(.07, .07 + feather, abs(p.y - .38));
                    float innerThread = 1 - smoothstep(.035, .035 + feather, abs(p.y - .12));
                    float wakeRipples = .84 + .16 * sin(p.y * 13.0 - age * 16.0);
                    float aura = exp(-max(0, abs(p.y) - .52) * 5.2) * .38;
                    float alpha = body * i.color.a;
                    float3 ink = lerp(tint * .28, tint * 1.18, smoothstep(-.75, .42, p.y)) * wakeRipples;
                    float3 glowEdge = (crest * hot * 1.25 + innerThread * lerp(tint, hot, .65) * .62) * _Boost * .72;
                    return float4((ink + glowEdge) * alpha + tint * aura * i.color.a * _Boost * .45, alpha * .86);
                }
                else // 9 foreshortened guard arc, bright rim on a translucent coloured shell
                {
                    float2 q = float2(1.85 * p.x, p.y);
                    float radial = length(q);
                    float facing = smoothstep(-.14, .41, q.x);
                    float aa = max(.012, fwidth(radial));
                    float edge = .86 - radial;
                    float shell = smoothstep(-aa, aa, edge) * exp(-max(edge, 0) * 8.5);
                    float rim = 1 - smoothstep(.020, .020 + aa, abs(edge - .035));
                    float echo = 1 - smoothstep(.010, .010 + aa, abs(edge - .19));
                    float hex = .82 + .18 * sin(q.y * 22.0 + age * 14.0) * sin(q.x * 18.0);
                    float alpha = facing * i.color.a;
                    float3 ink = tint * .38 * shell * hex + lerp(tint, hot, .55) * rim * _Boost * 1.15 + tint * echo * .55;
                    return float4(ink * alpha, saturate((shell * .82 + echo * .26) * alpha));
                }

                float alpha = i.color.a;
                float3 rgb = tint * light * alpha * _Boost + tint * cover * alpha;
                return float4(rgb, saturate(cover * alpha));
            }
            ENDCG
        }
    }
}
