Shader "DollFight/Fighter Rim"
{
    Properties
    {
        _Color ("Tint", Color) = (1,1,1,1)
        _MainTex ("Albedo", 2D) = "white" {}
        _Glossiness ("Smoothness", Range(0,1)) = 0.18
        _Metallic ("Metallic", Range(0,1)) = 0
        _MetallicGlossMap ("Metallic (R) Smoothness (A)", 2D) = "white" {}
        _GlossMapScale ("Smoothness scale", Range(0,1)) = 1
        [Normal] _BumpMap ("Normal", 2D) = "bump" {}
        _BumpScale ("Normal strength", Float) = 1
        _EmissionMap ("Authored emission", 2D) = "white" {}
        _EmissionColor ("Authored emission colour", Color) = (0,0,0,0)
        _ShadowTint ("Cool shadow colour", Color) = (0.72,0.70,0.92,1)
        _RimColor ("Rim colour", Color) = (1,0.9,0.8,1)
        _RimPower ("Rim falloff", Range(0.5,8)) = 2.6
        _RimStrength ("Rim strength", Range(0,3)) = 0.9
        _HitFlash ("Hit flash", Range(0,1)) = 0
        _HitColor ("Hit colour", Color) = (1,1,1,1)
        _HitPoint ("World contact position", Vector) = (0,0,0,0)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        LOD 250
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows
        #pragma target 3.0
        #pragma multi_compile_local _ _NORMALMAP
        #pragma multi_compile_local _ _EMISSION
        #pragma multi_compile_local _ _METALLICGLOSSMAP
        sampler2D _MainTex, _BumpMap, _EmissionMap, _MetallicGlossMap;
        half _Glossiness, _Metallic, _GlossMapScale, _BumpScale, _RimPower, _RimStrength, _HitFlash;
        fixed4 _Color, _ShadowTint, _RimColor, _EmissionColor, _HitColor;
        float4 _HitPoint;
        struct Input { float2 uv_MainTex; float3 viewDir; float3 worldPos; };
        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
            half lum = dot(c.rgb, half3(.2126, .7152, .0722));
            o.Albedo = c.rgb * lerp(_ShadowTint.rgb, half3(1, 1, 1), saturate(lum * 1.7));
            #ifdef _NORMALMAP
            o.Normal = UnpackScaleNormal(tex2D(_BumpMap, IN.uv_MainTex), _BumpScale);
            #else
            // Writing o.Normal in every variant keeps IN.viewDir in tangent space
            // and prevents normal-less materials from evaluating rim against (0,0,0).
            o.Normal = half3(0, 0, 1);
            #endif
            #ifdef _EMISSION
            half3 authoredEmission = tex2D(_EmissionMap, IN.uv_MainTex).rgb * _EmissionColor.rgb;
            #else
            half3 authoredEmission = 0;
            #endif
            half3 viewDir = normalize(IN.viewDir + half3(0, 0, 1e-5));
            half fresnel = saturate(1 - saturate(dot(viewDir, o.Normal)));
            half rim = pow(max(fresnel, 1e-4), _RimPower);
            float3 offset = IN.worldPos - _HitPoint.xyz;
            half contact = saturate(1.0 - dot(offset, offset) / (.46 * .46));
            half hit = _HitFlash * contact * contact;
            o.Emission = authoredEmission + _RimColor.rgb * (rim * _RimStrength)
                + _HitColor.rgb * (hit * (.28 + .48 * lum) + .26 * rim * _HitFlash);
            o.Albedo = lerp(o.Albedo, _HitColor.rgb, hit * .24);
            #ifdef _METALLICGLOSSMAP
            fixed4 mg = tex2D(_MetallicGlossMap, IN.uv_MainTex);
            o.Metallic = mg.r;
            o.Smoothness = mg.a * _GlossMapScale;
            #else
            o.Metallic = _Metallic;
            o.Smoothness = _Glossiness;
            #endif
            o.Alpha = c.a;
        }
        ENDCG
    }
    Fallback "Standard"
}
