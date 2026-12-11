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
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD0; };
            struct v2f
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 viewDir : TEXCOORD1;
                float3 normal : TEXCOORD2;
                float4 projPos : TEXCOORD3;
            };
            v2f vert(appdata v)
            {
                v2f o;
                o.position = UnityObjectToClipPos(v.vertex);
                float3 world = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.viewDir = _WorldSpaceCameraPos - world;
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.uv = v.uv;
                o.projPos = ComputeScreenPos(o.position);
                COMPUTE_EYEDEPTH(o.projPos.z);
                return o;
            }
            fixed4 frag(v2f i) : SV_Target
            {
                half3 vdir = normalize(i.viewDir + half3(0, 0, 1e-5));
                half3 nrm = normalize(i.normal + half3(0, 1e-5, 0));
                half facing = pow(saturate(abs(dot(vdir, nrm))), 2.2);
                half topFade = smoothstep(0.0, 0.14, i.uv.y);
                half vertical = topFade * lerp(.82, .06, i.uv.y) * (1 - smoothstep(.68, 1, i.uv.y));
                float t = _Time.y;
                half shafts = .78 + .14 * sin(i.uv.x * 25.1327 + t * .65) + .08 * cos(i.uv.x * 43.9823 - i.uv.y * 7.5 - t * .42);
                half dust = .88 + .12 * sin(i.uv.y * 19.0 - t * 1.15 + sin(i.uv.x * 12.566));
                half softDepth = 1.0;
                if (i.projPos.w > 1e-4)
                {
                    float rawDepth = SAMPLE_DEPTH_TEXTURE_PROJ(_CameraDepthTexture, UNITY_PROJ_COORD(i.projPos));
                    if (rawDepth > 1e-5 && rawDepth < .99999)
                    {
                        float sceneDepth = LinearEyeDepth(rawDepth);
                        softDepth = saturate((sceneDepth - i.projPos.z) * 1.35);
                    }
                }
                return fixed4(_Color.rgb * dust, _Color.a * facing * vertical * shafts * softDepth);
            }
            ENDCG
        }
    }
}
