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
        _RampCenter ("Cel transition", Range(0,1)) = .53
        _RampSoftness ("Cel feather", Range(.01,.5)) = .14
        _ShadowWeight ("Cast shadow weight", Range(0,1)) = .55
        _SssStrength ("Warm terminator", Range(0,.4)) = .13
        _FaceNormalBlend ("Face smoothing", Range(0,1)) = 0
        _FaceForward ("Face forward", Vector) = (0,0,1,0)
        _Cutoff ("Alpha cutoff", Range(0,1)) = 0
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
        _RimColor ("Rim colour", Color) = (.88,.95,1,1)
        _RimPower ("Rim falloff", Range(0.5,8)) = 3.6
        _RimStrength ("Rim strength", Range(0,3)) = 0.9
        _RimCrisp ("Cel rim sharpness", Range(0,1)) = 0
        _HairSpec ("Anisotropic hair sheen", Range(0,1)) = 0
        _CavityStrength ("Curvature cavity AO", Range(0,1)) = 0
        _AuraPulse ("Power aura pulse", Range(0,1.5)) = 0
        _AuraColor ("Power aura colour", Color) = (1,0.8,0.4,1)
        _HitFlash ("Hit flash", Range(0,1.4)) = 0
        _HitColor ("Hit colour", Color) = (1,1,1,1)
        _HitPoint ("World contact position", Vector) = (0,0,0,0)
        [HideInInspector] _ScanProbeAtlas ("Scan light probes", 2D) = "black" {}
        [HideInInspector] _ScanProbeV ("Fighter probe row", Float) = 0.25
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Cull [_Cull]
        LOD 250
        CGPROGRAM
        #pragma surface surf AnimeCel fullforwardshadows addshadow exclude_path:deferred
        #pragma target 3.0
        #pragma multi_compile_local _ _NORMALMAP
        #pragma multi_compile_local _ _EMISSION
        #pragma multi_compile_local _ _METALLICGLOSSMAP
        #pragma multi_compile_local _ DOLLFIGHT_SCAN_PROBE
        #include "UnityPBSLighting.cginc"
        sampler2D _MainTex, _BumpMap, _EmissionMap, _MetallicGlossMap;
        half _Glossiness, _Metallic, _GlossMapScale, _BumpScale, _RimPower, _RimStrength, _HitFlash;
        half _RimCrisp, _HairSpec, _CavityStrength, _AuraPulse;
        fixed4 _Color, _RimColor, _EmissionColor, _HitColor, _AuraColor;
        float4 _HitPoint, _DuelRimDir, _FaceForward;
        half3 _DuelShadowColor;
        half _RampCenter, _RampSoftness, _ShadowWeight, _SssStrength, _FaceNormalBlend, _Cutoff;
        #if defined(DOLLFIGHT_SCAN_PROBE)
        sampler2D_float _ScanProbeAtlas;
        float _ScanProbeV;
        half4 ScanIrradiance(float3 worldNormal)
        {
            float4 n = float4(normalize(worldNormal), 1);
            float4 r = tex2Dlod(_ScanProbeAtlas, float4(.125, _ScanProbeV, 0, 0));
            float4 g = tex2Dlod(_ScanProbeAtlas, float4(.375, _ScanProbeV, 0, 0));
            float4 b = tex2Dlod(_ScanProbeAtlas, float4(.625, _ScanProbeV, 0, 0));
            half weight = tex2Dlod(_ScanProbeAtlas, float4(.875, _ScanProbeV, 0, 0)).a;
            return half4(max(0, float3(dot(r, n), dot(g, n), dot(b, n))), weight);
        }
        #endif

        inline void LightingAnimeCel_GI(SurfaceOutputStandard s, UnityGIInput data, inout UnityGI gi)
        {
            gi = UnityGlobalIllumination(data, s.Occlusion, s.Normal);
            #if defined(DOLLFIGHT_SCAN_PROBE)
            half4 probe = ScanIrradiance(s.Normal);
            gi.indirect.diffuse = lerp(gi.indirect.diffuse, probe.rgb * s.Occlusion, probe.a);
            #endif
        }
        inline half4 LightingAnimeCel(SurfaceOutputStandard s, half3 viewDir, UnityGI gi)
        {
            half3 N = normalize(s.Normal);
            half3 L = gi.light.dir;
            half halfLambert = dot(N,L)*.5+.5;
            // Unity folds both shadow and distance attenuation into gi.light.color.
            half source = max(max(_LightColor0.r,_LightColor0.g),_LightColor0.b);
            half shadow = saturate(max(max(gi.light.color.r,gi.light.color.g),gi.light.color.b)/max(source,.0001));
            half att = lerp(1.0,shadow,_ShadowWeight);
            half bandInput = halfLambert*att;
            half litBand = smoothstep(_RampCenter-_RampSoftness,_RampCenter+_RampSoftness,bandInput);
            half3 diffuseColor = lerp(s.Albedo*_DuelShadowColor,s.Albedo,litBand);
            half distanceToBand = (bandInput-_RampCenter)/.11;
            half sssMask = exp(-distanceToBand*distanceToBand)*_SssStrength;
            half3 warm = s.Albedo*half3(1,.42,.34)*sssMask;
            half3 H = normalize(viewDir+L+half3(0,0,.00001));
            half spec = pow(saturate(dot(N,H)),lerp(24,112,s.Smoothness));
            half3 glint = spec*lerp(half3(.024,.024,.024),s.Albedo,s.Metallic)*(.3+s.Smoothness);
            if (_HairSpec > .001)
            {
                // Dual-band shifted anisotropic angel-ring sheen along vertical hair flow.
                half3 flowAxis = normalize(cross(N, cross(half3(0,1,0), N)) + half3(0,1e-4,0));
                half tDotH1 = dot(flowAxis, normalize(H + N * .14));
                half tDotH2 = dot(flowAxis, normalize(H - N * .08));
                half sinTH1 = sqrt(max(0, 1 - tDotH1 * tDotH1));
                half sinTH2 = sqrt(max(0, 1 - tDotH2 * tDotH2));
                half halo1 = smoothstep(.72, .99, pow(sinTH1, 42));
                half halo2 = smoothstep(.65, .98, pow(sinTH2, 24)) * .45;
                glint += (s.Albedo * .65 + half3(.38,.40,.45)) * ((halo1 + halo2) * _HairSpec * litBand * .42);
            }
            #ifdef UNITY_PASS_FORWARDADD
            return half4(((diffuseColor+warm)*saturate(dot(N,L))*.24+glint)*gi.light.color,0);
            #else
            half3 direct = (diffuseColor*(.26+.56*litBand)+warm)*_LightColor0.rgb*att;
            return half4(direct+glint*gi.light.color+s.Albedo*gi.indirect.diffuse*.58,s.Alpha);
            #endif
        }

        struct Input { float2 uv_MainTex; float3 viewDir; float3 worldPos; float3 worldNormal; INTERNAL_DATA };
        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
            half lum = dot(c.rgb, half3(.2126, .7152, .0722));
            clip(c.a-_Cutoff);
            o.Albedo = c.rgb;
            o.Occlusion = 1;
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
            half3 target = normalize(_FaceForward.xyz+half3(0,.48,0));
            half3 targetTS = half3(dot(target,WorldNormalVector(IN,half3(1,0,0))),
                dot(target,WorldNormalVector(IN,half3(0,1,0))),dot(target,WorldNormalVector(IN,half3(0,0,1))));
            o.Normal = normalize(lerp(o.Normal,targetTS,_FaceNormalBlend));
            half3 viewDir = normalize(IN.viewDir + half3(0, 0, 1e-5));
            half fresnel = saturate(1 - saturate(dot(viewDir, o.Normal)));
            half3 normalWS = normalize(WorldNormalVector(IN, o.Normal));
            if (_CavityStrength > .001)
            {
                float curvature = length(ddx(normalWS)) + length(ddy(normalWS));
                half hemiAO = saturate(normalWS.y * .28 + .78);
                half foldAO = 1.0 - saturate(curvature * 1.15) * .45;
                o.Occlusion = lerp(1.0, hemiAO * foldAO, _CavityStrength);
            }
            half backMask = saturate(dot(normalWS, _DuelRimDir.xyz) * .65 + .35);
            half3 rimLight = _RimColor.rgb * backMask * saturate(normalWS.y * .5 + .5);
            #if defined(DOLLFIGHT_SCAN_PROBE)
            half4 edgeProbe = ScanIrradiance(normalWS);
            rimLight = lerp(rimLight, edgeProbe.rgb, edgeProbe.a);
            #endif
            half softRim = pow(fresnel, _RimPower);
            half crispRim = smoothstep(.56, .79, fresnel) * (.35 + .65 * backMask);
            half rim = lerp(softRim, max(softRim * .45, crispRim), _RimCrisp);
            half auraRim = _AuraPulse * smoothstep(.42, .84, fresnel);
            float3 offset = IN.worldPos - _HitPoint.xyz;
            half contact = saturate(1.0 - dot(offset, offset) / (.46 * .46));
            half hit = _HitFlash * contact * contact;
            half hotCore = _HitFlash * pow(contact, 5.0) * .85;
            o.Emission = authoredEmission + rimLight * (rim * _RimStrength * .68)
                + _AuraColor.rgb * (auraRim * .88)
                + _HitColor.rgb * (hit * (1.25 + .55 * lum))
                + half3(1, .98, .94) * hotCore;
            o.Albedo = lerp(o.Albedo, _HitColor.rgb, hit * .28);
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
