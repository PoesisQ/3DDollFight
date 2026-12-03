Shader "DollFight Attack FX/Impact Glow"
{
    Properties { _Tint ("Tint", Color) = (1,1,1,1) }
    SubShader
    {
        Tags { "Queue"="Transparent+10" "RenderType"="Transparent" }
        Blend SrcAlpha One
        Cull Back
        ZWrite Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct Varyings { float4 position : SV_POSITION; float3 normal : TEXCOORD0; float3 world : TEXCOORD1; half4 color : COLOR; };
            half4 _Tint;
            Varyings vert(appdata_full input)
            {
                Varyings output;
                output.position = UnityObjectToClipPos(input.vertex);
                output.world = mul(unity_ObjectToWorld, input.vertex).xyz;
                output.normal = UnityObjectToWorldNormal(input.normal);
                output.color = input.color * _Tint;
                return output;
            }
            half4 frag(Varyings input) : SV_Target
            {
                float3 view = normalize(_WorldSpaceCameraPos.xyz - input.world);
                float falloff = pow(saturate(dot(normalize(input.normal), view)), 3.4);
                return half4(input.color.rgb, input.color.a * falloff);
            }
            ENDCG
        }
    }
}
