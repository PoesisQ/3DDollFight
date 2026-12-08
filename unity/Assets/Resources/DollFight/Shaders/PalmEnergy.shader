Shader "DollFight/Palm Energy"
{
    Properties
    {
        _Tint ("Player colour", Color) = (.12,.79,1,1)
        _Shield ("Palm shield", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent+10" "RenderType"="Transparent" }
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float4 _Tint;
            float _Shield;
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
            float4 frag(Varyings i) : SV_Target
            {
                if (_Shield > .5)
                {
                    float r = length(i.local.xy);
                    float rim = smoothstep(.88, .97, r);
                    float ring = 1 - smoothstep(.008, .035, abs(r - .77));
                    float ripple = pow(saturate(.5 + .5 * cos(r * 18 - _Time.y * 5)), 8);
                    return float4(lerp(_Tint.rgb, 1, .8 * rim + .18 * ring),
                        .15 + .75 * rim + .36 * ring + .12 * ripple);
                }
                float face = saturate(dot(normalize(i.normal), normalize(i.view)));
                float3 p = normalize(i.local);
                float strands = pow(saturate(.5 + .5 * sin(11 * p.y + 5 * p.x * p.z + _Time.y * 4)), 10);
                float core = smoothstep(.38, .98, face);
                float edge = pow(1 - face, 3);
                return float4(lerp(_Tint.rgb, 1, saturate(.86 * core + .50 * edge + .35 * strands)), .77 + .23 * core);
            }
            ENDCG
        }
    }
}
