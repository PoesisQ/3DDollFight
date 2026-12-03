Shader "DollFight Attack FX/Mesh Spark"
{
    Properties
    {
        _Tint ("Tint", Color) = (1,1,1,1)
        _Gain ("Intensity", Range(0,3)) = 1.34
        _WhiteHeat ("White-hot core", Range(0,1)) = 0.76
        _Profile ("Taper", Range(0.2,2)) = 0.62
    }
    SubShader
    {
        Tags { "Queue"="Transparent+5" "RenderType"="Transparent" }
        Blend SrcAlpha One
        Cull Back
        ZWrite Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct Attributes
            {
                float4 position : POSITION;
                float3 normal : NORMAL;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
            };
            struct Varyings
            {
                float4 position : SV_POSITION;
                half4 color : COLOR;
                half2 uv : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float3 world : TEXCOORD2;
            };
            half4 _Tint;
            half _Gain;
            half _WhiteHeat;
            half _Profile;

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.position = UnityObjectToClipPos(input.position);
                output.color = input.color * _Tint;
                output.uv = input.uv;
                output.normal = UnityObjectToWorldNormal(input.normal);
                output.world = mul(unity_ObjectToWorld, input.position).xyz;
                return output;
            }
            half4 frag(Varyings input) : SV_Target
            {
                half along = saturate(input.uv.x);
                half taper = pow(saturate(sin(along * UNITY_PI)), _Profile);
                half3 view = normalize(_WorldSpaceCameraPos - input.world);
                half face = saturate(dot(normalize(input.normal), view));
                half inner = taper * pow(face, 0.66h) * _WhiteHeat * input.color.a;
                half3 outer = lerp(half3(1.0h, 0.31h, 0.042h), input.color.rgb, 0.56h + 0.35h * face);
                half3 heat = lerp(outer, half3(1.0h, 0.93h, 0.75h), inner);
                return half4(heat * _Gain, input.color.a * taper * lerp(0.52h, 1.0h, face));
            }
            ENDCG
        }
    }
}
