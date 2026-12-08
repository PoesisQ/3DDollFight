Shader "DollFight/Ice Crystal"
{
    Properties
    {
        _MainTex ("Crystal surface", 2D) = "white" {}
        _Tint ("Player colour", Color) = (.12,.79,1,1)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _Tint;

            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float3 view : TEXCOORD2;
            };

            Varyings vert(appdata_base v)
            {
                Varyings o;
                o.position = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord;
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.view = WorldSpaceViewDir(v.vertex);
                return o;
            }

            float4 frag(Varyings i) : SV_Target
            {
                float3 normal = normalize(i.normal);
                float3 view = normalize(i.view);
                float3 light = normalize(float3(-.36, .82, -.45));
                float edge = pow(1 - saturate(dot(normal, view)), 3);
                float shine = pow(saturate(dot(normal, normalize(light + view))), 14);
                float lightness = Luminance(tex2D(_MainTex, i.uv).rgb);
                float3 body = _Tint.rgb * (.24 + .68 * lightness + .32 * saturate(dot(normal, light)));
                float3 glint = lerp(_Tint.rgb, float3(.88, .98, 1), .78) * (.65 * edge + .76 * shine);
                return float4(body + glint, 1);
            }
            ENDCG
        }
    }
}
