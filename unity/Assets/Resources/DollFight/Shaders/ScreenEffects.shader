Shader "DollFight/ScreenEffects"
{
    // Small built-in pipeline post stack for the arena camera: soft-knee bloom,
    // highlight shoulder, anime-leaning colour grade, tinted vignette and short
    // impact kicks (white flash, chromatic split, radial zoom blur).
    Properties
    {
        _MainTex ("Source", 2D) = "black" {}
    }
    CGINCLUDE
    #include "UnityCG.cginc"
    sampler2D _MainTex;
    float4 _MainTex_TexelSize;
    sampler2D _BloomTex;
    float4 _Threshold;          // x threshold, y knee, z clamp
    float _BloomIntensity, _Saturation, _Contrast, _Vignette, _Flash, _Aberration, _Radial, _Shoulder, _ImpactFrame;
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
    float4 FragUp(Varyings i) : SV_Target { return float4(Box4(i.uv, .5), .62); }

    half3 Shoulder(half3 c)
    {
        // Above the knee, compress towards 1 instead of clipping saturated light.
        half3 over = max(c - _Shoulder, 0);
        half range = 1 - _Shoulder;
        half3 perChannel = min(c, _Shoulder) + over / (1 + over / range);
        half peak = max(max(c.r, c.g), c.b);
        half peakOut = max(max(perChannel.r, perChannel.g), perChannel.b);
        return lerp(perChannel, c * (peakOut / max(peak, 1e-4)), .55);
    }

    float4 FragComposite(Varyings i) : SV_Target
    {
        float2 uv = i.uv;
        float2 centre = uv - .5;
        half3 col;
        if (_Radial > .0005)
        {
            col = 0;
            [unroll] for (int k = 0; k < 8; k++)
            {
                float t = k / 7.0;
                col += tex2D(_MainTex, uv - centre * _Radial * t).rgb;
            }
            col *= 1.0 / 8.0;
        }
        else col = tex2D(_MainTex, uv).rgb;
        if (_Aberration > .00005)
        {
            float2 shift = centre * _Aberration * (.6 + 2.0 * dot(centre, centre));
            col.r = tex2D(_MainTex, uv + shift).r;
            col.b = tex2D(_MainTex, uv - shift).b;
        }
        col += tex2D(_BloomTex, uv).rgb * _BloomIntensity;
        half lum = dot(col, half3(.2126, .7152, .0722));
        col = max(0, lerp(lum.xxx, col, _Saturation));
        col = .18 * pow(max(col / .18, 1e-5), _Contrast);
        lum = dot(col, half3(.2126, .7152, .0722));
        col *= lerp(_ShadowTint.rgb, _HighlightTint.rgb, saturate(lum * 1.8));
        col = Shoulder(col);
        float2 v = centre * float2(1.0, .82);
        half vig = saturate(1 - _Vignette * pow(max(saturate(length(v) * 1.42), 1e-5), 2.4));
        col = lerp(_VignetteColor.rgb, col, vig);
        col = lerp(col, _FlashColor.rgb, saturate(_Flash));
        if (_ImpactFrame > .5)
        {
            half impactLum = dot(col, half3(.2126, .7152, .0722));
            half3 impact = lerp(half3(.012, .018, .045), half3(.82, .94, 1.0), 1 - impactLum);
            col = lerp(col, impact, .86);
        }
        return float4(col, 1);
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
    }
}
