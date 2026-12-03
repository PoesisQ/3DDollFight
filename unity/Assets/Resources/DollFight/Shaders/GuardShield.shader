Shader "DollFight/Guard Shield"
{
    Properties
    {
        _Tint ("Shield tint", Color) = (0.62, 0.86, 1, 1)
        _Opacity ("Opacity", Range(0, 1)) = 1
        _Impact ("Ripple origin in disk coordinates", Vector) = (0, 0, 0, 0)
        _Ripple ("Ripple progress", Range(0, 1)) = 1
    }
    SubShader
    {
        Tags { "Queue"="Transparent+10" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float4 _Tint, _Impact;
            float _Opacity, _Ripple;
            struct v2f { float4 position : SV_POSITION; float2 uv : TEXCOORD0; };

            v2f vert(appdata_base v)
            {
                v2f o;
                o.position = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord.xy * 2 - 1;
                return o;
            }

            float ridge(float distance, float center, float width)
            {
                float d = (distance - center) / width;
                return exp(-d * d);
            }

            float4 frag(v2f i) : SV_Target
            {
                float2 disk = i.uv;
                float radius = length(disk);
                float angle = atan2(disk.y, disk.x + 0.00001);
                float rim = ridge(radius, 0.966, 0.023);
                float border = ridge(radius, 0.905, 0.018);
                float sectors = smoothstep(0.25, 0.75, sin(12 * angle - _Time.y * 1.8));
                float scan = smoothstep(0.82, 1, cos((disk.y - _Time.y * 0.24) * 57)) * (1 - radius);

                float distanceFromImpact = length(disk - _Impact.xy);
                float decay = (1 - _Ripple) * (1 - _Ripple);
                float wave = ridge(distanceFromImpact, 0.09 + _Ripple * 1.85, 0.064) * decay;
                float echo = ridge(distanceFromImpact, 0.024 + _Ripple * 1.23, 0.12) * decay;
                float flash = exp(-distanceFromImpact * 6) * decay;

                float alpha = (0.072 + 0.055 * radius + 0.35 * rim + 0.17 * border * sectors
                    + 0.04 * scan + 0.35 * wave + 0.14 * echo + 0.18 * flash)
                    * (1 - smoothstep(0.986, 1, radius)) * _Opacity;
                float hot = saturate(0.74 * rim + 0.52 * border * sectors + wave + 0.3 * flash);
                float3 tint = lerp(_Tint.rgb, float3(0.88, 0.96, 1), hot);
                return float4(tint, saturate(alpha));
            }
            ENDCG
        }
    }
}
