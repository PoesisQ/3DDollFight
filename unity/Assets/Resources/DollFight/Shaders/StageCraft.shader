Shader "DollFight/StageCraft"
{
    Properties
    {
        _MainTex("Base colour",2D)="white" {}
        _Relief("Surface relief",2D)="bump" {}
        _Packed("Occlusion, roughness, metal",2D)="white" {}
        _Finish("Relief, roughness, metallic, emission",Vector)=(.6,.5,0,0)
        _Tile("Repeats per metre",Float)=1
        _Floor("Reactive surface",Float)=0
        _Strike("Impact position and age",Vector)=(0,0,0,9)
    }
    SubShader
    {
        Tags {"Queue"="Geometry" "RenderType"="Opaque"}
        Cull Off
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
            #include "WetSurface.cginc"
            sampler2D _MainTex,_Relief,_Packed;
            float4 _Finish,_KeyDir,_KeyTint,_SkyTint,_Strike,_ContactA,_ContactB,_ContactWeights;
            float _Floor,_Tile,_GroundY,_Room;
            float4 _SetOrigin; float3 _DuelShadowColor;
            struct App { float4 vertex:POSITION;float3 normal:NORMAL;float2 uv:TEXCOORD0;float4 color:COLOR; };
            struct V {float4 pos:SV_POSITION;float2 uv:TEXCOORD0;float3 world:TEXCOORD1;float3 n:TEXCOORD2;float4 color:COLOR;SHADOW_COORDS(3)};
            V vert(App v)
            {
                V o;float3 world=mul(unity_ObjectToWorld,v.vertex).xyz;
                if(_Floor>.5 && _Strike.w>=0 && _Strike.w<1.12 && abs(world.y-_GroundY)<.12)
                {
                    float d=length(world.xz-_Strike.xz);
                    float arrival=_Strike.w-d*.075;
                    float tremor=step(0,arrival)*sin(arrival*28)*exp(-max(0,arrival)*9.0)*saturate(1-d*.48);
                    world.y+=.031*tremor;
                    v.vertex=mul(unity_WorldToObject,float4(world,1));
                }
                o.pos=UnityObjectToClipPos(v.vertex);o.world=world;o.uv=v.uv*_Tile;
                o.n=UnityObjectToWorldNormal(v.normal);o.color=v.color;TRANSFER_SHADOW(o);return o;
            }
            float contact(float2 p,float2 at,float w)
            {
                float2 delta=p-at;float d=dot(delta,delta);
                return w*(.63*exp(-d*38)+.20*exp(-d*8.5));
            }
            float4 frag(V i):SV_Target
            {
                float3 N=normalize(i.n),Vw=normalize(_WorldSpaceCameraPos.xyz-i.world);
                if(dot(N,Vw)<0)N=-N;
                float2 uv=i.uv;
                float3 base=tex2D(_MainTex,uv).rgb,orm=tex2D(_Packed,uv).rgb;
                float3 detail=tex2D(_Relief,uv).rgb*2-1;
                float3 p1=ddx(i.world),p2=ddy(i.world);float2 a=ddx(uv),b=ddy(uv);
                float3 t=cross(p2,N)*a.x+cross(N,p1)*b.x;
                float3 bt=cross(p2,N)*a.y+cross(N,p1)*b.y;
                float norm=rsqrt(max(1e-7,max(dot(t,t),dot(bt,bt))));
                N=normalize(N+norm*.78*_Finish.x*(t*detail.x+bt*detail.y));
                float3 color=GammaToLinearSpace(i.color.rgb);
                float3 albedo=base*lerp(color,sqrt(max(color,.001)),.36);
                float rough=clamp(.53*orm.g+.47*_Finish.y,.14,.99),metal=saturate(_Finish.z+.20*orm.b);
                float wetMask = _Floor * smoothstep(.68,.95,N.y) * WetCoverage(i.world.xz) * (_Room > .5 ? .52 : .22);
                albedo *= 1 - .35 * wetMask;
                rough = lerp(rough, .11, wetMask);
                float shadow=SHADOW_ATTENUATION(i);
                float3 L=normalize(_KeyDir.xyz);
                float nl=saturate(dot(N,L)),nv=saturate(dot(N,Vw));
                float sky=saturate(.55+.45*N.y);float ao=.50+.50*orm.r;
                float3 ambient=(.18+.79*sky)*_SkyTint.rgb;
                float3 lit=albedo*(ambient+_KeyTint.rgb*(.14+1.42*nl)*lerp(_DuelShadowColor*.65,1,shadow))*ao*(1-.41*metal);
                float3 f0=lerp(float3(.046,.046,.046),albedo*1.55,metal);
                float3 fres=f0+(1-f0)*pow(1-nv,5);
                float spec=SurfaceGGX(N,Vw,L,rough);
                float3 R=reflect(-Vw,N);
                float strip=StripReflection(R,L) * wetMask;
                lit+=fres*(_KeyTint.rgb*spec*(1.45-.7*rough)*shadow+_SkyTint.rgb*(.24+.48*saturate(R.y))*metal);
                float3 wetSky=lerp(float3(.20,.23,.39),float3(.46,.65,.81),saturate(.3+.7*R.y));
                lit=lerp(lit,wetSky,wetMask*(.06+.36*pow(1-nv,2.2)));
                lit+=f0*strip*_KeyTint.rgb*(.46+.62*metal);
                if(_Room>.5)
                {
                    float3 room=i.world-_SetOrigin.xyz;
                    float bay=floor(atan2(room.z,room.x)*1.591549+.5)*.6283185;
                    float2 radial=float2(cos(bay),sin(bay));
                    float2 tangent=float2(radial.y,-radial.x);
                    float2 plan=7.4*radial+.96*sign(dot(room.xz,tangent))*tangent;
                    float3 light=float3(plan.x,2.08,plan.y)-room;
                    float d2=dot(light,light);
                    float falloff=2.35/(.82+d2*1.6);
                    float lambert=saturate(dot(N,light*rsqrt(max(.001,d2))));
                    lit+=albedo*float3(1.32,.62,.21)*falloff*(.18+.82*lambert);
                }
                if(_Finish.w>0)lit+=color*_Finish.w;

                if(_Floor>.5 && abs(i.world.y-_GroundY)<.14)
                {
                    float dark=contact(i.world.xz,_ContactA.xy,_ContactWeights.x)+contact(i.world.xz,_ContactA.zw,_ContactWeights.y)
                              +contact(i.world.xz,_ContactB.xy,_ContactWeights.z)+contact(i.world.xz,_ContactB.zw,_ContactWeights.w);
                    lit*=1-.78*saturate(dark);
                }
                return float4(lerp(lit, unity_FogColor.rgb, .66 * (1-exp(-unity_FogParams.x * unity_FogParams.x * dot(_WorldSpaceCameraPos.xyz-i.world,_WorldSpaceCameraPos.xyz-i.world)))),1);
            }
            ENDCG
        }
        UsePass "Legacy Shaders/VertexLit/SHADOWCASTER"
    }
}
