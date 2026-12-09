Shader "DollFight/StageClay"
{
 SubShader
 {
  Tags { "RenderType"="Opaque" }
  Cull Off
  Pass
  {
   CGPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #pragma target 3.0
   #include "UnityCG.cginc"
   struct App {float4 vertex:POSITION;float3 normal:NORMAL;};
   struct V {float4 pos:SV_POSITION;float3 world:TEXCOORD0;float3 n:TEXCOORD1;};
   V vert(App v) { V o;o.pos=UnityObjectToClipPos(v.vertex);o.world=mul(unity_ObjectToWorld,v.vertex).xyz;o.n=UnityObjectToWorldNormal(v.normal);return o; }
   float4 frag(V i):SV_Target
   {
    float3 n=normalize(i.n),v=normalize(_WorldSpaceCameraPos.xyz-i.world);
    if(dot(n,v)<0)n=-n;
    float3 key=normalize(float3(-.55,.82,-.26));
    float light=saturate(dot(n,key)),sky=.5+.5*n.y;
    float rim=pow(1-saturate(dot(n,v)),3);
    float edge=saturate(length(ddx(n))+length(ddy(n)));
    float3 value=float3(.095,.117,.137)+float3(.13,.16,.18)*sky+float3(.49,.44,.36)*light;
    value+=.041*rim+.045*pow(saturate(dot(n,normalize(key+v))),19);
    return float4(value*(.84-.24*edge),1);
   }
   ENDCG
  }
 }
}
