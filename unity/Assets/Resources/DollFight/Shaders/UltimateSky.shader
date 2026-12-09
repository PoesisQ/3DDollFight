Shader "DollFight/UltimateSky"
{
    Properties
    {
        _Theme ("Earth palette", Float) = 0
        [HideInInspector] _Vista ("Cinematic panorama", 2D) = "black" {}
        _Accent ("Ultimate light color", Color) = (1,.18,.027,1)
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Opaque" }
        Cull Off
        ZWrite Off
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float _Theme, _CutB, _Age, _VistaReady;
            sampler2D _Vista;
            float4 _Accent;

            struct Varyings { float4 pos : SV_POSITION; float3 world : TEXCOORD0; };
            Varyings vert(float4 vertex : POSITION)
            {
                Varyings o;
                o.pos = UnityObjectToClipPos(vertex);
                o.world = mul(unity_ObjectToWorld, vertex).xyz;
                return o;
            }

            float hash(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * .1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            float cloud(float2 p)
            {
                float2 cell = floor(p);
                float2 f = frac(p);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(hash(cell), hash(cell + float2(1,0)), f.x),
                    lerp(hash(cell + float2(0,1)), hash(cell + 1), f.x), f.y);
            }

            float4 frag(Varyings i) : SV_Target
            {
                float3 ray = normalize(i.world - _WorldSpaceCameraPos);
                if (_CutB >= 3.5)
                {
                    // Continue the existing arena panorama above the open top of its horizon cylinder.
                    float azimuth=atan2(ray.x,ray.z);
                    float3 rim=tex2D(_Vista,float2(.5+.47*sin(azimuth),.975)).rgb*.88;
                    float cap=smoothstep(.40,.98,ray.y);
                    float2 uv=ray.xz/max(.20,ray.y+.15)*2.8+float2(.012,-.006)*_Age;
                    float clouds=.56*cloud(uv)+.29*cloud(uv*2.13)+.15*cloud(uv*4.67);
                    float3 zenith=_CutB<4.5 ? float3(.045,.091,.155) : float3(.067,.14,.26);
                    return float4(lerp(rim,zenith+clouds*float3(.13,.15,.18),cap),1);
                }
                if (_CutB > .5)
                {
                    float angle = atan2(ray.z,ray.x);
                    float h = ray.y;
                    if (_VistaReady > .5)
                    {
                        float2 uv=float2(.5+angle/6.2831853,.50+asin(clamp(h,-1,1))/3.1415926);
                        float3 panorama=tex2D(_Vista,uv).rgb;
                        if (_CutB>2.5)
                            panorama=lerp(dot(panorama,float3(.21,.72,.07)).xxx,panorama,.79)*float3(.91,.87,.95)+float3(.008,.006,.033);
                        return float4(panorama,1);
                    }
                    float2 sector = float2(angle*8,h*24);
                    if (_CutB < 1.5)
                    {
                        float3 night = lerp(float3(.015,.035,.094),float3(.026,.18,.23),exp(-abs(h-.10)*3));
                        float band = .28+.14*sin(angle*2.0+.3)+.055*sin(angle*5.0-.2);
                        float sheet = exp(-abs(h-band)*5.7)*smoothstep(band-.16,band+.015,h);
                        float rays = .18+.82*pow(cloud(float2(angle*39+_Age*.045,h*1.8)),2.0);
                        night += sheet*rays*lerp(float3(.03,.93,.61),float3(.30,.32,.92),saturate((h-band)*2.5));
                        float2 star = float2(angle*75,h*112);
                        float pin = (1-smoothstep(.025,.18,length(frac(star)-.5)))*step(.78,hash(floor(star)));
                        night += pin*smoothstep(.02,.45,h)*float3(.67,.80,1);
                        float ridge = .035+.064*sin(angle*7)+.038*sin(angle*13)+.018*sin(angle*29);
                        night=lerp(night,float3(.09,.17,.25),1-smoothstep(ridge-.003,ridge+.002,h));
                        night+=float3(.17,.25,.28)*exp(-abs(h-ridge)*155)*step(h,ridge+.002);
                        return float4(night,1);
                    }
                    float3 ceiling = lerp(float3(.076,.021,.105),float3(.018,.021,.090),saturate(h));
                    ceiling += .12*cloud(sector)*float3(.35,.19,.62);
                    float2 grid = ray.xz/max(.09,h)*5;
                    float2 bars=1-smoothstep(float2(.012,.012),float2(.054,.054),abs(frac(grid)-.5));
                    ceiling *= 1-saturate(bars.x+bars.y)*.69*smoothstep(.10,.25,h);
                    return float4(ceiling,1);
                }
                float horizon = exp(-abs(ray.y + .055) * 5.5);
                float3 zenith = lerp(float3(.020,.036,.081), float3(.040,.071,.121), _Theme);
                float3 haze = zenith * .80 + _Accent.rgb * lerp(.13,.16,_Theme);
                float2 field = ray.xz / max(.24, ray.y + .38);
                field = field * float2(.85,1.13) + float2(.038,.027) * _Time.y;
                float density = cloud(field * 3.2) * .7 + cloud(field * 7.3) * .3;
                float coverage = smoothstep(.34,.81,density) * (.28+.72*horizon);
                float moonlight = pow(saturate(dot(ray, normalize(float3(-.63,.29,-.64)))), 13);
                float3 cast = lerp(_Accent.rgb, 1.0, .12) * lerp(.40,.72,_Theme);
                float3 color = lerp(zenith, haze, horizon * .69);
                color *= 1 - .49 * coverage;
                color += cast * (coverage * horizon * .22 + moonlight * .26);
                return float4(color, 1);
            }
            ENDCG
        }
    }
}
