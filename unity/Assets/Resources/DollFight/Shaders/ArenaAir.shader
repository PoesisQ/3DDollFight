Shader "DollFight/ArenaAir"
{
    Properties { _Theme("Set",Float)=0 }
    SubShader { Tags {"Queue"="Transparent" "RenderType"="Transparent"} Cull Off ZWrite Off Blend SrcAlpha OneMinusSrcAlpha
        Pass { CGPROGRAM
        #pragma vertex vert
        #pragma fragment frag
        #include "UnityCG.cginc"
        float _Theme;
        struct A {float4 vertex:POSITION;float2 uv:TEXCOORD0;float2 data:TEXCOORD1;};
        struct V {float4 pos:SV_POSITION;float2 uv:TEXCOORD0;float3 clock:TEXCOORD1;};
        V vert(A v)
        {
            V o;float t=_Time.y, phase=v.data.x,plume=v.data.y;
            float u=frac(phase+t*(_Theme<.5?.84:plume>.5?.073:.19));
            if(_Theme<.5)v.vertex.xyz+=float3(-.47,-2.14,0)*(u-.5);
            else if(_Theme<1.5)v.vertex.xyz+=float3(.11*sin(t*.77+phase*6),u*.54,.08*cos(t*.37+phase*9));
            else v.vertex.xyz+=float3((u-.5)*(plume>.5?3.8:1.7),.11*sin(t*.71+phase*11),0);
            o.pos=UnityObjectToClipPos(v.vertex);o.uv=v.uv*2-1;o.clock=float3(u,phase,plume);return o;
        }
        float4 frag(V i):SV_Target
        {
            float2 p=i.uv;float u=i.clock.x,seed=i.clock.y;
            float fade=saturate(8*min(u,1-u));
            float density=saturate(1-dot(p,p));
            if(_Theme<.5)return float4(.45,.68,.72,density*fade*.27);
            if(_Theme<1.5)return float4(1,.68,.29,density*density*fade*(.21+.39*seed));
            float mist=.51+.28*sin(3.7*p.x+sin(4*p.y+seed*8))+.15*cos(5.1*p.y-2.1*p.x);
            return float4(.56,.72,.74,density*density*fade*(i.clock.z>.5?.20*mist:.49));
        }
        ENDCG }
    }
}
