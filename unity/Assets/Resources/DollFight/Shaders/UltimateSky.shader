Shader "DollFight/UltimateSky"
{
    Properties
    {
        _Theme ("Earth palette", Float) = 0
        _Accent ("Ultimate light color", Color) = (1,.18,.027,1)
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Opaque" }
        Cull Off
        ZWrite Off
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float _Theme;
            float4 _Accent;

            struct Varyings { float4 pos : SV_POSITION; float3 world : TEXCOORD0; };
            Varyings vert(float4 vertex : POSITION)
            {
                Varyings o;
                o.pos = UnityObjectToClipPos(vertex);
                o.world = mul(unity_ObjectToWorld, vertex).xyz;
                return o;
            }

            float hash(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * .1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            float cloud(float2 p)
            {
                float2 cell = floor(p);
                float2 f = frac(p);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(hash(cell), hash(cell + float2(1,0)), f.x),
                    lerp(hash(cell + float2(0,1)), hash(cell + 1), f.x), f.y);
            }

            float4 frag(Varyings i) : SV_Target
            {
                float3 ray = normalize(i.world - _WorldSpaceCameraPos);
                float horizon = exp(-abs(ray.y + .055) * 5.5);
                float3 zenith = lerp(float3(.020,.036,.081), float3(.040,.071,.121), _Theme);
                float3 haze = zenith * .80 + _Accent.rgb * lerp(.13,.16,_Theme);
                float2 field = ray.xz / max(.24, ray.y + .38);
                field = field * float2(.85,1.13) + float2(.038,.027) * _Time.y;
                float density = cloud(field * 3.2) * .7 + cloud(field * 7.3) * .3;
                float coverage = smoothstep(.34,.81,density) * (.28+.72*horizon);
                float moonlight = pow(saturate(dot(ray, normalize(float3(-.63,.29,-.64)))), 13);
                float3 cast = lerp(_Accent.rgb, 1.0, .12) * lerp(.40,.72,_Theme);
                float3 color = lerp(zenith, haze, horizon * .69);
                color *= 1 - .49 * coverage;
                color += cast * (coverage * horizon * .22 + moonlight * .26);
                return float4(color, 1);
            }
            ENDCG
        }
    }
}
