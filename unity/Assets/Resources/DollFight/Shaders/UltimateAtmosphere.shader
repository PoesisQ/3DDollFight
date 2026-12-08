Shader "DollFight/UltimateAtmosphere"
{
    Properties
    {
        _DstBlend ("Destination blend", Float) = 1
        _Age ("Elapsed seconds", Float) = 0
        [HideInInspector] _EmberMap ("Flame plume", 2D) = "black" {}
        [HideInInspector] _ImpactMap ("Impact sparks", 2D) = "black" {}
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
            sampler2D _EmberMap;
            sampler2D _ImpactMap;
            struct Attributes { float4 pos : POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };
            struct Varyings { float4 pos : SV_POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; float3 local : TEXCOORD1; };
            Varyings vert(Attributes v)
            {
                Varyings o;
                o.pos = UnityObjectToClipPos(v.pos);
                o.color = v.color;
                o.uv = v.uv;
                o.local = v.pos.xyz;
                return o;
            }
            float fireNoise(float2 p)
            {
                float2 cell=floor(p), f=frac(p);
                f=f*f*(3-2*f);
                float4 grid=dot(cell,float2(127.1,311.7))+float4(0,127.1,311.7,438.8);
                float4 value=frac(sin(grid)*43758.5453);
                return lerp(lerp(value.x,value.y,f.x),lerp(value.z,value.w,f.x),f.y);
            }
            float4 frag(Varyings i) : SV_Target
            {
                if(i.uv.x>=18)
                {
                    float across=i.uv.x-18;
                    float fibre=fireNoise(float2(i.local.x*3+i.local.z*2,i.local.y*9));
                    float grain=.5+.5*sin(43*across+fibre*4.2);
                    float edge=sin(saturate(across)*3.14159);
                    return float4(i.color.rgb,i.color.a*edge*(.32+.43*grain+.21*fibre));
                }
                if(i.uv.x>=16)
                {
                    float2 p=2*(i.uv-float2(16.5,.5));
                    float phase=dot(i.local.xz,float2(3.1,2.7))-_Age*2.2;
                    float curl=sin(3.4*p.y+phase)+.43*sin(6.9*p.x-2.9*p.y+phase);
                    float n=.5+.29*sin(4.1*p.x+curl+phase)+.17*sin(6.3*p.y-2.7*p.x+1.4*curl);
                    float density=(.47+.49*n)*(1-smoothstep(.28+.13*n,.98,length(p)));
                    return float4(i.color.rgb*(.79+.28*n),i.color.a*density);
                }
                if(i.uv.x>=14)
                {
                    float2 p=2*(i.uv-float2(14.5,.5));
                    float n=.60*fireNoise(p*7.5)+.27*fireNoise(p*19)+.13*fireNoise(p*43);
                    float radius=length(p);
                    float margin=.79+.34*(n-.5)-radius;
                    float imprint=smoothstep(-.06,.15,margin)*(.39+.59*n);
                    return float4(i.color.rgb*(.68+.37*n),i.color.a*imprint);
                }
                if(i.uv.x>=12)
                {
                    float height=i.uv.x-12;
                    float2 advect=float2(atan2(i.local.z,i.local.x)*3.7-_Age*6.4, i.local.y*6.5-_Age*.7);
                    float n=.66*fireNoise(advect)+.34*fireNoise(advect*2.3+7.1);
                    float band=1-abs(2*height-1);
                    return float4(i.color.rgb,.53*i.color.a*band*smoothstep(.18,.79,n));
                }
                if(i.uv.x>=10)
                {
                    float2 uv=float2(i.uv.x-10,i.uv.y);
                    float3 light=tex2D(_ImpactMap,uv).rgb;
                    float2 edge=smoothstep(float2(0,0),float2(.045,.045),min(uv,1-uv));
                    float energy=max(light.r,max(light.g,light.b));
                    return float4(light*i.color.rgb,smoothstep(.014,.26,energy)*edge.x*edge.y*i.color.a);
                }
                if(i.uv.x>=8)
                {
                    float2 uv=float2(i.uv.x-8,i.uv.y);
                    float seed=dot(i.local.xz,float2(2.71,1.87));
                    float lift=uv.y*uv.y;
                    float2 sampleUV=uv;
                    sampleUV.x+=lift*(.032*sin(uv.y*12-_Age*5.6+seed)+.019*sin(uv.y*24-_Age*8.1));
                    sampleUV.y+=.017*sin(uv.x*10+uv.y*12-_Age*6.6+seed);
                    float3 light=tex2D(_EmberMap,saturate(sampleUV)).rgb;
                    float energy=max(light.r,max(light.g,light.b));
                    float2 edge=smoothstep(float2(0,0),float2(.085,.075),min(uv,1-uv));
                    float density=smoothstep(.009,.23,energy)*edge.x*edge.y;
                    return float4(light*(1.04+.06*sin(_Age*13+uv.y*9)),density*i.color.a);
                }
                if(i.uv.x>=6)
                {
                    float h=i.uv.y, x=(i.uv.x-6.5)*2;
                    float seed=dot(i.local.xz,float2(2.41,1.73));
                    float2 flow=float2(x*2.4+seed,h*3.3-_Age*2.5);
                    float n=.64*fireNoise(flow)+.25*fireNoise(flow*2.17+4.3)+.11*fireNoise(flow*4.07);
                    float swirl=.24*sin(5*h+seed+_Age*2)*h+(n-.5)*.63;
                    float shape=1-abs(x-swirl)/max(.10,(1-h)*.79+.14);
                    float density=shape+(n-.52)*1.67-h*.28;
                    float alpha=smoothstep(.10,.50,density)*smoothstep(0,.095,h)*(1-smoothstep(.68,1,h));
                    float heat=saturate(density*.64+(1-h)*.32);
                    float3 flame=lerp(float3(.69,.027,.004),float3(1,.28,.012),smoothstep(.24,.72,heat));
                    flame=lerp(flame,float3(1,.77,.16),smoothstep(.70,.99,heat));
                    return float4(flame,alpha*i.color.a);
                }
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
