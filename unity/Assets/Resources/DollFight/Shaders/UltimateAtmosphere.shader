Shader "DollFight/UltimateAtmosphere"
{
    Properties
    {
        _DstBlend ("Destination blend", Float) = 1
        _Age ("Elapsed seconds", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+20" }
        Cull Off
        ZWrite Off
        Blend SrcAlpha [_DstBlend]
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float _Age;
            struct Attributes { float4 pos : POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };
            struct Varyings { float4 pos : SV_POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };
            Varyings vert(Attributes v)
            {
                Varyings o;
                o.pos = UnityObjectToClipPos(v.pos);
                o.color = v.color;
                o.uv = v.uv;
                return o;
            }
            float4 frag(Varyings i) : SV_Target
            {
                if (i.uv.x >= 4.0)
                {
                    float h = i.uv.y;
                    float x = 2*(i.uv.x - 4.5);
                    float phase = _Age*14.0;
                    float curl = sin(h*10.0-phase) * h * .28 + sin(h*22.0-phase*1.31) * .08;
                    float width = (1-h)*.79+.085+sin(h*22.0-phase*.86)*.07;
                    float body = 1-smoothstep(.26,1.0,abs(x-curl)/max(.06,width));
                    float tongue = saturate(sin(h*19.0+x*9.0-phase*(.87+.16*x))*.43+.66);
                    float lift = smoothstep(0,.08,h)*(1-smoothstep(.69,1.0,h));
                    float hot = saturate(body*tongue*(1.4-.71*h));
                    return float4(lerp(i.color.rgb, float3(1.0,.86,.58), hot*.59),
                        i.color.a * pow(body,1.3) * tongue * lift);
                }
                float ribbon = step(1.5, i.uv.x);
                float2 p = 2 * (i.uv - float2(.5 + 2*ribbon, .5));
                float r = lerp(length(p), abs(p.x), ribbon);
                float soft = 1.0 - smoothstep(.01,1,r);
                float core = pow(saturate(1-r), 3);
                float textureWave = .85 + .15 * sin(9 * p.x + 6 * p.y + sin(7 * p.y));
                return float4(i.color.rgb * (1.0 + .65 * core), i.color.a * soft * textureWave);
            }
            ENDCG
        }
    }
}
