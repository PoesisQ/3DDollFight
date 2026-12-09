Shader "DollFight/ArenaSurface"
{
    Properties { _StoneMap ("Masonry",2D)="white" {} _GrainMap ("Worn surface",2D)="gray" {} _Crag ("Cliff rock",2D)="gray" {} _CragNormal ("Rock relief",2D)="bump" {} _StoneNormal ("Paving relief",2D)="bump" {} _Theme ("Set",Float)=0 }
    SubShader
    {
        Tags {"Queue"="Geometry" "RenderType"="Opaque"}
        Cull Off ZWrite On
        Pass
        {
            Tags {"LightMode"="ForwardBase"}
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_fwdbase nolightmap nodirlightmap nodynlightmap novertexlight
            #include "UnityCG.cginc"
            #include "AutoLight.cginc"
            sampler2D _StoneMap,_GrainMap,_Crag,_CragNormal,_StoneNormal; float _Theme; float4 _SideGlow;
            struct App {float4 vertex:POSITION; float3 normal:NORMAL; float4 color:COLOR; float2 type:TEXCOORD1;};
            struct Vin {float4 pos:SV_POSITION; float3 p:TEXCOORD0; float3 norm:TEXCOORD1; float4 tint:COLOR; float type:TEXCOORD2; float3 view:TEXCOORD3; SHADOW_COORDS(4)};
            Vin vert(App v)
            {
                Vin o;
                float3 p=v.vertex.xyz;
                if(v.type.x>3.5 && v.type.x<4.5)
                {
                    float w=v.type.y,phase=_Time.y*2.4+p.x*2.1+p.z*.75;
                    p.z+=w*(.075*sin(phase)+.032*sin(phase*2.17));
                    p.x+=w*.057*sin(phase*.83);
                    p.y+=w*.025*cos(phase*1.7);
                }
                o.pos=UnityObjectToClipPos(float4(p,1));o.p=p;o.norm=v.normal;o.type=v.type.x;o.tint=v.color;
                o.view=mul(unity_WorldToObject,float4(_WorldSpaceCameraPos,1)).xyz-p;
                TRANSFER_SHADOW(o);
                return o;
            }
            float4 frag(Vin i) : SV_Target
            {
                float3 n=normalize(i.norm+.00001), view=normalize(i.view);
                float style=i.type;
                if(dot(n,view)<0)n=-n;
                float2 uv=abs(n.y)>.62 ? i.p.xz : abs(n.x)>.68 ? i.p.zy : i.p.xy;
                float stone=(style<.5 || (style>6.5 && style<8.5))?1:0;
                float cliff=style>7.5 && style<8.5?1:0;
                float deck=style>5.5 && style<6.5?1:0;
                float metal=(style>.5 && style<2.5)?1:0;
                float floorMat=(style>5.5 && style<8.5)?1:0;
                // Triplanar face orientation provides the tangent frame without per-vertex tangents.
                float3 tangent=abs(n.y)>.62?float3(1,0,0):abs(n.x)>.68?float3(0,0,1):float3(1,0,0);
                float3 bitangent=abs(n.y)>.62?float3(0,0,1):float3(0,1,0);
                float2 st=uv*(cliff>.5?.70:.69);
                float3 grainRGB=tex2D(_GrainMap,uv*.56).rgb;
                float grain=dot(grainRGB,float3(.30,.49,.21));
                float3 rock=tex2D(_Crag,st).rgb;
                float3 paving=tex2D(_StoneMap,st).rgb;
                float3 relief=cliff>.5 ? tex2D(_CragNormal,st).rgb : tex2D(_StoneNormal,st).rgb;
                n=normalize(n+(tangent*(2*relief.r-1)+bitangent*(2*relief.g-1))*(stone>.5?.78:deck>.5?.29:.11));
                float3 tint=GammaToLinearSpace(i.tint.rgb);
                float3 K=_Theme<.5?float3(.86,.76,.70):_Theme<1.5?float3(1,.62,.33):float3(.98,.84,.71);
                float3 rim=_Theme<.5?float3(.12,.31,.46):_Theme<1.5?float3(.19,.15,.27):float3(.27,.43,.52);
                float3 key=normalize(float3(-.62,.69,-.34));
                float ndl=saturate(dot(n,key));
                float shadow=SHADOW_ATTENUATION(i);
                float3 baseColor=tint*(.36+2.35*grain);
                if(stone>.5) baseColor=tint*(cliff>.5?(.19+rock*3.95):(.19+paving*3.1));
                if(cliff>.5) baseColor=lerp(baseColor,dot(baseColor,float3(.26,.59,.15))*float3(.82,.97,1.05),.59);
                if(deck>.5) baseColor=tint*(.14+1.88*grainRGB);
                if(metal>.5) baseColor*=.65+.55*smoothstep(.12,.42,grain);
                if(style>2.5 && style<3.5) baseColor*=.74+.36*grain;
                if(style>3.5 && style<4.5) baseColor*=(.69+.26*sin(i.p.y*31+i.p.x*4))*(.82+.40*grain);
                float3 color=baseColor*(rim*(.28+.30*saturate(n.y))+.13+K*(.14+1.24*ndl)*shadow);
                if(_Theme>.5 && _Theme<1.5)
                {
                    float2 lamp=float2(abs(i.p.x)-2.52,i.p.z-2.56);
                    color+=baseColor*float3(.84,.31,.064)/(1+dot(lamp,lamp)*1.75);
                }
                float3 halfDir=normalize(view+key);
                color+=(.013+.27*metal+.12*deck)*pow(saturate(dot(n,halfDir)),18.+metal*23.)*K*(.33+grain)*shadow;
                if(style>4.5 && style<5.5)
                {
                    float f=_Theme>.5 && _Theme<1.5?.86+.1*sin(_Time.y*7+i.p.x*4)+.04*sin(_Time.y*13+i.p.z):1;
                    color=tint*(1.30*f)+float3(.04,.032,.025);
                    if(_Theme<.5) color*=.84+.29*(i.p.x>0?_SideGlow.x:_SideGlow.y);
                }
                float3 reflected=reflect(-view,n);
                float3 skyReflection=lerp(float3(.05,.095,.13),float3(.22,.32,.40),saturate(.3+.7*reflected.y));
                float beacon=pow(saturate(dot(reflected,normalize(float3(.38,.12,.92)))),18);
                skyReflection+=float3(.52,.27,.09)*beacon;
                if(floorMat>.5)
                {
                    float fresnel=pow(1-saturate(dot(n,view)),2.2);
                    float puddle=saturate(.53+.31*sin(i.p.x*2.7+i.p.z*3.4)+.23*cos(i.p.z*5.7-i.p.x*.69)+1.85*(grain-.22));
                    float wet=_Theme<.5?.77*puddle:_Theme<1.5?.16:.13;
                    color=lerp(color,skyReflection,wet*(.24+.76*fresnel));
                    if(deck>.5)
                    {
                        float dist=abs(sin(i.p.x*19+i.p.z*4.2))*.032;
                        color+=float3(.40,.20,.063)*puddle*exp(-abs(abs(i.p.x)-2.80-dist)*3.3)*(.25+.75*fresnel);
                    }
                }
                float haze=saturate((length(i.view)-6)/23)*.15;
                return float4(lerp(color,rim*.40,haze),1);
            }
            ENDCG
        }
        UsePass "Legacy Shaders/VertexLit/SHADOWCASTER"
    }
}
