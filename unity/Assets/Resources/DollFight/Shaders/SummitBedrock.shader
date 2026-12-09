Shader "DollFight/SummitBedrock"
{
    Properties
    {
        _Rock("Weathered granite",2D)="gray"{}
        _Normal("Fractures",2D)="bump"{}
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            Tags {"LightMode"="ForwardBase"}
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fwdbase nolightmap nodirlightmap nodynlightmap novertexlight
            #include "UnityCG.cginc"
            #include "AutoLight.cginc"
            sampler2D _Rock,_Normal;
            float4 _KeyDir;
            struct App {float4 vertex:POSITION;float3 normal:NORMAL;float4 color:COLOR;};
            struct V {float4 pos:SV_POSITION;float3 p:TEXCOORD0;float3 normal:TEXCOORD1;float4 color:COLOR;SHADOW_COORDS(2)};
            V vert(App v)
            {
                V o;o.pos=UnityObjectToClipPos(v.vertex);o.p=v.vertex.xyz;o.normal=v.normal;o.color=v.color;
                TRANSFER_SHADOW(o);return o;
            }
            float4 frag(V i):SV_Target
            {
                float3 n=normalize(i.normal);
                float3 w=pow(abs(n),4);w/=max(.001,w.x+w.y+w.z);
                float3 p=i.p;
                float2 x=float2(p.z*.51+p.y*.13,p.y*.43-p.z*.05);
                float2 y=p.xz*.47;
                float2 z=float2(p.x*.53-p.y*.16,p.y*.45+p.x*.06);
                float3 raw=tex2D(_Rock,x).rgb*w.x+tex2D(_Rock,y).rgb*w.y+tex2D(_Rock,z).rgb*w.z;
                float3 mx=tex2D(_Normal,x).rgb*2-1,my=tex2D(_Normal,y).rgb*2-1,mz=tex2D(_Normal,z).rgb*2-1;
                float3 slopes=w.x*float3(0,mx.y,mx.x)+w.y*float3(my.x,0,my.y)+w.z*float3(mz.x,mz.y,0);
                float3 detail=normalize(n+.71*(slopes-n*dot(n,slopes)));
                float luminance=dot(raw,float3(.28,.55,.17));
                float macro=tex2D(_Rock,(p.xz+float2(p.y*.72,-p.y*.35))*.094).g;
                float3 albedo=lerp(luminance.xxx,raw,.16)*float3(.81,.88,.93)*i.color.rgb;
                albedo*=.78+.50*macro;
                float layer=.5+.5*sin(5.8*(p.y+.20*p.x-.12*p.z)+3.6*macro+raw.r*2.1);
                albedo*=.89+.17*smoothstep(.08,.76,layer);
                float lichen=smoothstep(.47,.85,n.y)*smoothstep(.21,.41,macro);
                albedo=lerp(albedo,albedo*float3(.82,.98,.74),lichen*.65);
                float sun=saturate(dot(detail,normalize(_KeyDir.xyz)));
                float facingUp=saturate(.57+.43*detail.y);
                float3 light=float3(.35,.44,.52)*(.53+.64*facingUp)+float3(1.12,.99,.82)*(.17+sun*.95)*lerp(.32,1,SHADOW_ATTENUATION(i));
                float3 result=albedo*light;
                float mist=smoothstep(10,29,length(p.xz))*.45;
                return float4(lerp(result,float3(.19,.25,.32),mist),1);
            }
            ENDCG
        }
        UsePass "Legacy Shaders/VertexLit/SHADOWCASTER"
    }
}

