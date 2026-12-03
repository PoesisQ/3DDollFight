Shader "DollFight Attack FX/Foot Trail"
{
    Properties { _Tint ("Tint", Color) = (0.84,0.91,1,0.76) _Fade ("Fade", Range(0,1)) = 1 }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Blend SrcAlpha One
        Cull Off
        ZWrite Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct Varyings { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            float4 _Tint;
            float _Fade;
            Varyings vert(appdata_full input)
            {
                Varyings output;
                output.pos = UnityObjectToClipPos(input.vertex);
                output.uv = input.texcoord.xy;
                return output;
            }
            half4 frag(Varyings input) : SV_Target
            {
                float u = input.uv.x;
                float v = input.uv.y;
                float width = lerp(0.30, 0.07, u);
                float center = 0.65 + 0.022 * sin(u*41.0) + 0.013 * sin(u*91.0);
                float crossSection = saturate(1.0 - abs(v - center) / width);
                float mist = saturate(1.0 - abs(v - center + 0.15) / (width*1.58));
                float strand = saturate(1.0 - abs(v - center - 0.16) / (width*0.29));
                float lifetime = pow(saturate(1 - u), 1.0) * smoothstep(0.0, 0.075, u);
                float textureDetail = 0.84 + 0.16 * sin(u*66.1 + v*19.7);
                float strength = (1.24 * pow(crossSection, 1.2) + 0.26 * mist + 0.26 * strand) * lifetime * textureDetail;
                return half4(_Tint.rgb, saturate(strength * _Fade * _Tint.a));
            }
            ENDCG
        }
    }
}
