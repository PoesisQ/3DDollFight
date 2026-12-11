Shader "DollFight/ScreenEffects"
{
    Properties
    {
        _MainTex ("Source", 2D) = "black" {}
    }
    CGINCLUDE
    #include "UnityCG.cginc"
    sampler2D _MainTex;
    float4 _MainTex_TexelSize;
    sampler2D _BloomTex;
    UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
    float _FocusDepth;
    float4 _ImpactTint;
    float4 _Shockwave;          // xy viewport impact centre, z normalized progress (-1 off), w strength
    float4 _Threshold;          // x threshold, y knee, z clamp
    float _BloomIntensity, _Saturation, _Contrast, _Vignette, _Flash, _Aberration, _Radial, _ImpactFrame, _AmbientOcclusion;
    float4 _ShadowTint, _HighlightTint, _VignetteColor, _FlashColor;

    struct Varyings { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
    Varyings vert(appdata_img v) { Varyings o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord; return o; }

    half3 Box4(float2 uv, float scale)
    {
        float4 d = _MainTex_TexelSize.xyxy * float4(-1, -1, 1, 1) * scale;
        half3 s = tex2D(_MainTex, uv + d.xy).rgb + tex2D(_MainTex, uv + d.zy).rgb +
                  tex2D(_MainTex, uv + d.xw).rgb + tex2D(_MainTex, uv + d.zw).rgb;
        return s * .25;
    }

    half3 Prefilter(half3 c)
    {
        c = min(c, _Threshold.z);
        half brightness = max(c.r, max(c.g, c.b));
        half soft = clamp(brightness - _Threshold.x + _Threshold.y, 0, 2 * _Threshold.y);
        soft = soft * soft / (4 * _Threshold.y + 1e-5);
        half contribution = max(soft, brightness - _Threshold.x) / max(brightness, 1e-5);
        return c * contribution;
    }

    float4 FragPrefilter(Varyings i) : SV_Target { return float4(Prefilter(Box4(i.uv, 1)), 1); }
    float4 FragDown(Varyings i) : SV_Target { return float4(Box4(i.uv, 1), 1); }
    // Retain the local glow on the destination level. The weights sum to one
    // at every step, so a higher render resolution does not amplify the bloom.
    float4 FragUp(Varyings i) : SV_Target { return float4(Box4(i.uv, .78), .65); }

    // Fitted ACES RRT + ODT (Stephen Hill), linear sRGB input and output.
    float3 AcesFilm(float3 c)
    {
        const float3x3 inputMatrix = float3x3(.59719,.35458,.04823, .076,.90834,.01566, .02840,.13383,.83777);
        const float3x3 outputMatrix = float3x3(1.60475,-.53108,-.07367, -.10208,1.10813,-.00605, -.00327,-.07276,1.07602);
        c = mul(inputMatrix, max(0, c));
        float3 a = c * (c + .0245786) - .000090537;
        float3 b = c * (.983729 * c + .432951) + .238081;
        return saturate(mul(outputMatrix, a / b));
    }

    float2 DepthUV(float2 uv)
    {
        #if UNITY_UV_STARTS_AT_TOP
        if (_MainTex_TexelSize.y < 0) uv.y = 1 - uv.y;
        #endif
        return uv;
    }

    float4 FragComposite(Varyings i) : SV_Target
    {
        float2 uv = i.uv;
        float aspect = _MainTex_TexelSize.z / max(1.0, _MainTex_TexelSize.w);
        float shockWaveDispersion = 0;
        if (_Shockwave.z >= 0 && _Shockwave.w > .001)
        {
            float2 toPixel = (uv - _Shockwave.xy) * float2(aspect, 1.0);
            float dist = length(toPixel);
            float radius = lerp(.02, .56, sqrt(_Shockwave.z));
            float width = lerp(.045, .095, _Shockwave.z);
            float band = (dist - radius) / width;
            float ring = exp(-band * band) * -band;
            float fade = pow(1.0 - _Shockwave.z, 1.65);
            float2 dir = dist > 1e-4 ? (toPixel / dist) * float2(1.0 / aspect, 1.0) : float2(0, 0);
            float warp = ring * fade * _Shockwave.w * .018;
            uv = saturate(uv + dir * warp);
            shockWaveDispersion = abs(ring) * fade * _Shockwave.w * .006;
        }

        float2 centre = uv - .5;
        half3 col;
        float pixelNoise = frac(52.9829189 * frac(dot(floor(i.pos.xy), float2(.06711056, .00583715))));
        float rawCenter = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, DepthUV(uv));
        bool validDepth = rawCenter > 1e-5 && rawCenter < .99999;
        float centerDepth = validDepth ? LinearEyeDepth(rawCenter) : _FocusDepth;

        float radial = _Radial;
        if (radial > .0005)
        {
            float2 radialOrigin = _Shockwave.z >= 0 ? _Shockwave.xy : float2(.5, .5);
            float2 radialVec = uv - radialOrigin;
            col = 0;
            [unroll] for (int k = 0; k < 8; k++)
            {
                float t = k / 7.0;
                col += tex2D(_MainTex, uv - radialVec * radial * t).rgb;
            }
            col *= 1.0 / 8.0;
        }
        else
        {
            float blur = validDepth ? smoothstep(3.4, 9.8, centerDepth - _FocusDepth) : 0;
            col = tex2D(_MainTex, uv).rgb;
            if (blur > .01)
            {
                // 8-tap golden-angle Vogel disk depth-aware bokeh eliminates boxy 4-tap artifacts.
                half3 acc = col;
                float weightSum = 1.0;
                float2 radiusUV = abs(_MainTex_TexelSize.xy) * (3.6 * blur);
                float baseAngle = pixelNoise * 6.2831853;
                [unroll] for (int k = 0; k < 8; k++)
                {
                    float r = sqrt((k + .5) / 8.0);
                    float theta = k * 2.3999632 + baseAngle;
                    float s, c;
                    sincos(theta, s, c);
                    float2 sampleUV = uv + float2(c, s) * (r * radiusUV);
                    float sampleRaw = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, DepthUV(sampleUV));
                    float sampleDepth = (sampleRaw > 1e-5 && sampleRaw < .99999) ? LinearEyeDepth(sampleRaw) : centerDepth;
                    float w = smoothstep(2.4, 6.5, sampleDepth - _FocusDepth);
                    acc += tex2D(_MainTex, sampleUV).rgb * w;
                    weightSum += w;
                }
                col = lerp(col, acc / weightSum, .82 * blur);
            }
        }

        // Lightweight screen-space depth contact/crevice AO within the near arena volume.
        if (validDepth && _AmbientOcclusion > .001 && centerDepth < 14.0)
        {
            float2 aoRadius = abs(_MainTex_TexelSize.xy) * clamp(10.0 / max(1.0, centerDepth), 1.5, 5.5);
            float occ = 0;
            float baseAngle = pixelNoise * 6.2831853;
            [unroll] for (int k = 0; k < 4; k++)
            {
                float theta = k * 1.5707963 + baseAngle;
                float s, c;
                sincos(theta, s, c);
                float2 sUV = DepthUV(uv + float2(c, s) * aoRadius);
                float sRaw = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, sUV);
                if (sRaw > 1e-5 && sRaw < .99999)
                {
                    float diff = centerDepth - LinearEyeDepth(sRaw);
                    occ += step(.018, diff) * smoothstep(.55, .06, diff);
                }
            }
            float aoFade = 1.0 - smoothstep(8.0, 14.0, centerDepth);
            float ao = 1.0 - saturate(occ * .25) * _AmbientOcclusion * aoFade;
            col *= lerp(lerp(_ShadowTint.rgb * .62, float3(1, 1, 1), ao), ao.xxx, .55);
        }

        float split = _Aberration + shockWaveDispersion;
        if (split > .00005)
        {
            float2 shift = centre * split * (.6 + 2.0 * dot(centre, centre));
            col.r = tex2D(_MainTex, uv + shift).r;
            col.b = tex2D(_MainTex, uv - shift).b;
        }
        col += tex2D(_BloomTex, uv).rgb * _BloomIntensity;
        half lum = dot(col, half3(.2126, .7152, .0722));
        col = max(0, lerp(lum.xxx, col, _Saturation));
        col = .18 * pow(max(col / .18, 1e-5), _Contrast);
        lum = dot(col, half3(.2126, .7152, .0722));
        col *= lerp(_ShadowTint.rgb, _HighlightTint.rgb, saturate(lum * 1.8));
        col += half3(.008,.012,.024)*(1-saturate(lum*3));
        col = AcesFilm(col);
        float2 v = centre * float2(1.0, .82);
        half vig = saturate(1 - _Vignette * pow(max(saturate(length(v) * 1.42), 1e-5), 2.4));
        col = lerp(_VignetteColor.rgb, col, vig);
        // Apply noise in display space so the same amplitude works above and below mid-grey.
        float3 display = LinearToGammaSpace(col);
        float noise = frac(52.9829189 * frac(dot(floor(i.pos.xy) + floor(_Time.y * 60), float2(.06711056,.00583715))));
        col = GammaToLinearSpace(saturate(display + (noise - .5) * .004));
        if (_ImpactFrame > .5)
        {
            half impactLum = dot(col, half3(.2126, .7152, .0722));
            float2 hitVec = (uv - _Shockwave.xy) * float2(aspect, 1.0);
            float hitAngle = atan2(hitVec.y, hitVec.x);
            float speedLines = pow(saturate(.5 + .5 * sin(hitAngle * 38.0 + _ImpactFrame * 7.0)), 6.0) * smoothstep(.08, .48, length(hitVec));
            half paper = smoothstep(.21 - speedLines * .08, .36, impactLum);
            col = lerp(GammaToLinearSpace(half3(.038,.074,.162)),
                       GammaToLinearSpace(half3(.965,.985,1)),paper);
            float2 offset=abs(_MainTex_TexelSize.xy)*float2(2,1);
            half3 delta=tex2D(_MainTex,uv+offset).rgb-tex2D(_MainTex,uv-offset).rgb;
            half edge=smoothstep(.11,.44,abs(dot(delta,half3(.2126,.7152,.0722)))) + speedLines * .28;
            col=lerp(col,_ImpactTint.rgb,saturate(edge)*(_ImpactFrame>1.5?.92:.54));
        }
        else col = lerp(col, _FlashColor.rgb, saturate(_Flash));
        return float4(col, 1);
    }
    // Studio captures keep coverage for the lobby glass and tone-map before the LDR store.
    float4 FragPortrait(Varyings i) : SV_Target
    {
        half4 portrait = tex2D(_MainTex,i.uv);
        return half4(AcesFilm(portrait.rgb),portrait.a);
    }
    ENDCG

    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment FragPrefilter
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment FragDown
            ENDCG
        }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment FragUp
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment FragComposite
            #pragma target 3.0
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment FragPortrait
            ENDCG
        }
    }
}
