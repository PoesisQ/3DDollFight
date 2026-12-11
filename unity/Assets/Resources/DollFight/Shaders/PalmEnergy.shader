Shader "DollFight/Palm Energy"
{
    Properties
    {
        _Tint ("Player colour", Color) = (.12,.79,1,1)
        _Shield ("Palm shield", Float) = 0
        _Charge ("Charge intensity", Range(0, 1.5)) = 0.7
    }
    SubShader
    {
        Tags { "Queue"="Transparent+10" "RenderType"="Transparent" }
        ZWrite Off
        Cull Off
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            float4 _Tint;
            float _Shield, _Charge;
            struct Varyings
            {
                float4 pos : SV_POSITION;
                float3 local : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float3 view : TEXCOORD2;
            };
            Varyings vert(appdata_base v)
            {
                Varyings o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.local = 2 * v.vertex.xyz;
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.view = WorldSpaceViewDir(v.vertex);
                return o;
            }

            float HexDist(float2 p)
            {
                p = abs(p);
                return max(dot(p, float2(.5, .8660254)), p.x);
            }

            float HexGrid(float2 uv)
            {
                const float2 s = float2(1.0, 1.7320508);
                float4 hC = floor(float4(uv, uv - float2(.5, 1.0)) / s.xyxy) + .5;
                float4 h = float4(uv - hC.xy * s, uv - (hC.zw + .5) * s);
                float2 nearest = dot(h.xy, h.xy) < dot(h.zw, h.zw) ? h.xy : h.zw;
                return .5 - HexDist(nearest);
            }

            float4 frag(Varyings i) : SV_Target
            {
                float3 hot = float3(1.0, .98, .95);
                if (_Shield > .5)
                {
                    float r = length(i.local.xy);
                    float disc = 1.0 - smoothstep(.96, 1.0, r);
                    if (disc <= .001) return 0;
                    float rim = smoothstep(.80, .96, r);
                    float innerRing = 1.0 - smoothstep(.008, .032, abs(r - .74));
                    float ripple = pow(saturate(.5 + .5 * cos(r * 16.0 - _Time.y * 6.5)), 6.0);
                    float hex = (1.0 - smoothstep(.014, .052, HexGrid(i.local.xy * 4.6))) * smoothstep(.18, .88, r);
                    float hdrGain = 1.25 + .95 * rim + .55 * hex * ripple;
                    float3 col = lerp(_Tint.rgb, hot, saturate(.72 * rim + .35 * innerRing + .42 * hex * ripple)) * hdrGain;
                    float alpha = saturate((.10 + .72 * rim + .36 * innerRing + .34 * hex * (.45 + .55 * ripple) + .12 * ripple) * disc);
                    return float4(col, alpha);
                }

                float3 nrm = normalize(i.normal);
                float3 vdir = normalize(i.view);
                if (dot(nrm, vdir) < 0) nrm = -nrm;
                float face = saturate(dot(nrm, vdir));
                float3 p = normalize(i.local + 1e-5);
                float t = _Time.y * (3.4 + 2.8 * _Charge);
                float gyroidA = sin(p.x * 8.5 + t) * cos(p.y * 8.5 - t * .75) + sin(p.y * 8.5 + t * .6) * cos(p.z * 8.5 + t) + sin(p.z * 8.5 - t * .8) * cos(p.x * 8.5);
                float gyroidB = sin(p.y * 14.0 - t * 1.35 + p.x * 6.0) * cos(p.z * 13.0 + t * 1.15);
                float arcs = pow(saturate(1.0 - abs(gyroidA) * .85), 6.0) + pow(saturate(.5 + .5 * gyroidB), 9.0) * .65;
                float core = pow(smoothstep(.34, .98, face), 1.65);
                float edge = pow(1.0 - face, 2.5);
                float pulse = .92 + .14 * sin(_Time.y * (9.0 + 6.0 * _Charge));
                float hdr = (1.35 + .75 * _Charge) * pulse;
                float3 rgb = lerp(_Tint.rgb, hot, saturate(.88 * core + .48 * edge + .52 * arcs)) * hdr;
                float outAlpha = saturate(.66 + .32 * core + .24 * arcs + .35 * edge);
                return float4(rgb, outAlpha);
            }
            ENDCG
        }
    }
}
