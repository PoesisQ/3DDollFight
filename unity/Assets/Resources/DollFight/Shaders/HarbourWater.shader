Shader "DollFight/HarbourWater"
{
    Properties
    {
        _Slope("Periodic wind waves, slopes and crests",2D)="gray"{}
        _Shore("Submerged structures, distance and shelter",2D)="black"{}
        _NearReflection("First shore reflection",2D)="gray"{}
        _FarReflection("Second shore reflection",2D)="gray"{}
    }
    SubShader
    {
        Tags { "Queue"="Geometry+10" "RenderType"="Opaque" }
        Cull Back ZWrite On
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _Slope,_Shore,_NearReflection,_FarReflection;
            float4 _ProbeA,_ProbeB;
            float _Day,_Clock,_Baked;
            struct Varyings {float4 clip:SV_POSITION;float3 local:TEXCOORD0;float2 gradient:TEXCOORD1;};
            void wave(float2 x,float2 direction,float k,float amplitude,float rate,inout float h,inout float2 grad)
            {
                float phase=dot(x,direction)*k+_Clock*rate;
                h+=amplitude*sin(phase);grad+=amplitude*k*cos(phase)*direction;
            }
            Varyings vert(appdata_base v)
            {
                Varyings o;
                float h=0;float2 ds=0;
                wave(v.vertex.xz,float2(.87,.49),2.18,.023,1.72,h,ds);
                wave(v.vertex.xz,float2(-.46,.89),3.10,.012,-1.91,h,ds);
                wave(v.vertex.xz,float2(.96,-.28),.95,.022,-1.13,h,ds);
                v.vertex.y+=h*lerp(.73,1,_Day);
                o.local=v.vertex.xyz;o.gradient=ds*lerp(.73,1,_Day);o.clip=UnityObjectToClipPos(v.vertex);return o;
            }
            float2 spherical(float3 d)
            {
                return float2(.5+atan2(d.x,d.z)*.159154943,.5+asin(clamp(d.y,-1,1))*.318309886);
            }
            float3 projected(float3 p,float3 ray,float3 probe)
            {
                float3 lo=lerp(float3(-9,-1,-2),float3(-13,-1.4,-13),_Day);
                float3 hi=lerp(float3(9,4.8,13),float3(13,6.2,13),_Day);
                float3 farWall=lerp(lo,hi,step(0,ray));
                float3 hit=(farWall-p)/(sign(ray+1e-6)*max(abs(ray),.0001));
                float t=max(.20,min(hit.x,min(hit.y,hit.z)));
                float3 corrected=normalize(p+t*ray-probe);
                float2 edge=max(lo.xz-p.xz,p.xz-hi.xz);
                return normalize(lerp(corrected,ray,smoothstep(-.1,4.0,max(edge.x,edge.y))));
            }
            float lampGlint(float3 p,float3 n,float3 v,float3 source,float spread)
            {
                float3 to=source-p;
                float3 halfAngle=normalize(normalize(to)+v);
                return pow(saturate(dot(n,halfAngle)),spread)/(1+.046*dot(to,to));
            }
            float4 frag(Varyings i):SV_Target
            {
                float3 camera=mul(unity_WorldToObject,float4(_WorldSpaceCameraPos,1)).xyz;
                float3 v=normalize(camera-i.local);
                float2 p=i.local.xz;
                float4 shore=tex2D(_Shore,p/32+.5);
                float2 drift=float2(.033,-.012)*_Clock;
                float3 a=tex2D(_Slope,p*.207+drift).rgb;
                float3 b=tex2D(_Slope,float2(p.y,-p.x)*.393+float2(-.021,.014)*_Clock+.327).rgb;
                float fade=1-smoothstep(9,44,length(camera-i.local));
                float2 slope=i.gradient+(a.rg-.5)*(.54+.18*_Day)+(float2(-b.g,b.r)-float2(-.5,.5))*(.26*fade);
                float3 n=normalize(float3(-slope.x,1,-slope.y));
                float3 r=reflect(-v,n);
                r.y=max(.021,r.y);r=normalize(r);
                float lod=lerp(.72,2.20,1-fade)+.45*shore.g;
                float3 ra=tex2Dlod(_NearReflection,float4(spherical(projected(i.local,r,_ProbeA.xyz)),0,lod)).rgb;
                float3 rb=tex2Dlod(_FarReflection,float4(spherical(projected(i.local,r,_ProbeB.xyz)),0,lod)).rgb;
                float along=dot(p-_ProbeA.xz,_ProbeB.xz-_ProbeA.xz)/dot(_ProbeB.xz-_ProbeA.xz,_ProbeB.xz-_ProbeA.xz);
                float3 reflection=lerp(ra,rb,smoothstep(0,1,along));
                float3 atmospheric=lerp(float3(.14,.22,.29),float3(.51,.56,.62),_Day)*(.9+.34*r.y);
                reflection=lerp(atmospheric,reflection,_Baked);
                float facing=saturate(dot(n,v));
                float fres=.026+.974*pow(1-facing,5);
                float3 deep=lerp(float3(.009,.029,.035),float3(.015,.047,.058),_Day);
                float3 shallow=lerp(float3(.035,.088,.088),float3(.052,.128,.123),_Day);
                float3 body=lerp(deep,shallow,.20+.60*shore.g+.09*a.b)*(1-.39*shore.r);
                float3 color=lerp(body,reflection,saturate(lerp(.24,.32,_Day)+.79*fres));
                // Reflected lanterns form broken highlights aligned with their actual quayside positions.
                float spec=lampGlint(i.local,n,v,lerp(float3(-3.56,2.35,3.05),float3(-7.15,2.1,-1.28),_Day),185)
                          +lampGlint(i.local,n,v,lerp(float3(3.56,2.35,3.05),float3(1.30,2.1,-7.15),_Day),215);
                color+=spec*float3(1.47,.78,.32)*lerp(.94,.47,_Day);
                float foam=shore.r*smoothstep(.49,.75,.62*a.b+.38*b.b+.15*shore.b);
                color=lerp(color,lerp(float3(.32,.40,.40),float3(.60,.68,.63),_Day),foam*.48);
                return float4(color,1);
            }
            ENDCG
        }
    }
}

