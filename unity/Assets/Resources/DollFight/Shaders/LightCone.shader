Shader "DollFight/Light Cone"
{
    Properties { _Color ("Beam colour", Color) = (0.8,0.85,1,0.12) }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Blend SrcAlpha One
        ZWrite Off
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            fixed4 _Color;
            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD0; };
            struct v2f { float4 position : SV_POSITION; float2 uv : TEXCOORD0; float3 viewDir : TEXCOORD1; float3 normal : TEXCOORD2; };
            v2f vert(appdata v)
            {
                v2f o;
                o.position = UnityObjectToClipPos(v.vertex);
                float3 world = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.viewDir = _WorldSpaceCameraPos - world;
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.uv = v.uv;
                return o;
            }
            fixed4 frag(v2f i) : SV_Target
            {
                half3 vdir = normalize(i.viewDir + half3(0, 0, 1e-5));
                half3 nrm = normalize(i.normal + half3(0, 1e-5, 0));
                half facing = pow(max(saturate(abs(dot(vdir, nrm))), 1e-4), .65);
                half vertical = lerp(.72, .08, i.uv.y) * (1 - smoothstep(.72, 1, i.uv.y));
                return fixed4(_Color.rgb, _Color.a * facing * vertical);
            }
            ENDCG
        }
    }
}
