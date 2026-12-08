Shader "DollFight/UltimateGround"
{
    Properties
    {
        _BaseTex ("Stone albedo", 2D) = "white" {}
        [HideInInspector] _Vista ("Cinematic panorama", 2D) = "black" {}
        _DetailTex ("Stone tangent-space normal", 2D) = "bump" {}
        _SurfaceTex ("Occlusion roughness metallic", 2D) = "white" {}
        _Ground ("Ground plane", Float) = 0
        _Theme ("Earth palette", Float) = 0
        _Accent ("Ultimate light color", Color) = (1,.18,.027,1)
        _Pulse ("Accent", Float) = 0
        _FogTint ("Horizon", Color) = (.012,.005,.009,1)
        _Lamp ("Light position", Vector) = (0,3,0,1)
        _FighterA ("First fighter", Vector) = (0,0,0,0)
        _FighterB ("Second fighter", Vector) = (0,0,0,0)
        _FootContact ("Sole proximity", Vector) = (0,0,0,0)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _BaseTex, _DetailTex, _SurfaceTex, _Vista;
            float _VistaReady;
            float _Ground, _Theme, _Pulse, _CutB;
            float4 _FogTint, _FighterA, _FighterB, _FootContact, _Lamp, _Accent;

            struct Attributes { float4 pos : POSITION; float3 normal : NORMAL; fixed4 color : COLOR; };
            struct Varyings
            {
                float4 pos : SV_POSITION;
                float3 local : TEXCOORD0;
                float3 normal : TEXCOORD1;
                fixed4 color : COLOR;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.pos = UnityObjectToClipPos(v.pos);
                o.local = v.pos.xyz;
                o.normal = v.normal;
                o.color = v.color;
                return o;
            }

            float insetStroke(float value, float thickness)
            {
                return 1 - smoothstep(thickness, thickness + max(.002, fwidth(value)), abs(value));
            }

            float footShadow(float2 floorPoint, float2 foot, float strength)
            {
                float2 d = floorPoint - foot;
                return strength * (.77*exp(-dot(d,d)*32)+.23*exp(-dot(d,d)*7));
            }

            float4 frag(Varyings i, float face : VFACE) : SV_Target
            {
                float3 eye = mul(unity_WorldToObject, float4(_WorldSpaceCameraPos, 1)).xyz;
                float3 view = normalize(eye - i.local);
                float3 normal = _Ground > .5 ? float3(0,1,0) : normalize(i.normal) * (face >= 0 ? 1 : -1);
                float3 weights = abs(normal);
                float3 tangent = weights.x > .70 ? float3(0,0,1) : float3(1,0,0);
                float3 bitangent = weights.y > .62 ? float3(0,0,1) : float3(0,1,0);
                float2 tex = float2(dot(tangent,i.local), dot(bitangent,i.local)) * (_Ground > .5 ? .91 : .67);
                float3 detail = tex2D(_DetailTex, tex).xyz * 2 - 1;
                float3 stone = tex2D(_BaseTex, tex).rgb;
                float3 surface = tex2D(_SurfaceTex, tex).rgb;
                float3 n = normalize(normal + .45 * (tangent * detail.x + bitangent * detail.y));
                float3 localLighting = _Lamp.xyz - i.local;
                float distanceSquared = dot(localLighting,localLighting);
                float3 key = localLighting * rsqrt(max(distanceSquared, .001));
                float3 ambient = lerp(float3(.41,.45,.62), float3(.50,.71,.84), _Theme);
                float3 tint = lerp(float3(.91,.61,.44), float3(.81,.93,1.0), _Theme);
                float3 hot = lerp(_Accent.rgb, 1.0, .29);
                float diffuse = saturate(dot(n,key)) * (1.42 + 1.85*_Pulse) / (1 + distanceSquared * .30);
                float shade = lerp(.73,1.11,surface.r);
                float spec = pow(saturate(dot(n,normalize(view+key))),lerp(54,15,surface.g)) *
                    lerp(.42,.14,surface.g) * diffuse;
                float3 baseTint = _Ground > .5 ? tint : i.color.rgb;
                float angle = atan2(i.local.z, i.local.x) - .18;
                float torchAngle = round(angle*1.27323954)*.78539816 + .18;
                float3 torch = float3(cos(torchAngle)*5.24,1.13,sin(torchAngle)*5.24);
                float3 byTorch = torch-i.local;
                float flicker = .94+.06*sin(torchAngle*17+_Time.y*8);
                float torchLight = (1-_Theme)*flicker*saturate(dot(n,normalize(byTorch))) /
                    (.55+dot(byTorch,byTorch));
                float3 lit = stone * shade * baseTint * (ambient + hot * diffuse) + spec * hot;
                lit += stone * _Accent.rgb * torchLight*.84;
                float radius = length(i.local.xz);
                if (_Ground > .5)
                {
                    float inset = insetStroke(radius - 3.08,.009) + .48 * insetStroke(radius - 3.25,.012);
                    float tintStrength = (.43 + .37*_Pulse) * (.7 + .3*surface.r);
                    lit += inset * tintStrength * lerp(float3(.22,.086,.020), float3(.18,.19,.17), _Theme);
                    float contact = footShadow(i.local.xz,_FighterA.xy,_FootContact.x) +
                        footShadow(i.local.xz,_FighterA.zw,_FootContact.y) +
                        footShadow(i.local.xz,_FighterB.xy,_FootContact.z) +
                        footShadow(i.local.xz,_FighterB.zw,_FootContact.w);
                    lit *= 1 - .76*saturate(contact);
                }
                float fog = smoothstep(_Ground > .5 ? 5.0 : 6.7, 18.5, length(i.local.xz));
                if (_CutB>.5)
                {
                    if (_Ground>.5)
                    {
                        float contact=footShadow(i.local.xz,_FighterA.xy,_FootContact.x)+footShadow(i.local.xz,_FighterA.zw,_FootContact.y)
                            +footShadow(i.local.xz,_FighterB.xy,_FootContact.z)+footShadow(i.local.xz,_FighterB.zw,_FootContact.w);
                        if (_CutB<1.5)
                        {
                            float drift=.5+.5*sin(i.local.x*1.7+i.local.z*.54+detail.x*1.9);
                            lit=(float3(.25,.40,.57)+float3(.11,.14,.13)*drift+stone*.14)*(1-.58*saturate(contact));
                            lit+=hot*diffuse*.15;
                        }
                        else if (_CutB>2.5)
                        {
                            float2 brick=float2(i.local.x*1.66+floor(i.local.z*2.5)*.5,i.local.z*2.5);
                            float2 seam=smoothstep(float2(.022,.022),float2(.054,.054),min(frac(brick),1-frac(brick)));
                            float mortar=seam.x*seam.y;
                            float amber=.88+.12*sin(floor(brick.x)*17.1+floor(brick.y)*4.04);
                            lit=(float3(.46,.19,.096)+stone*float3(.56,.42,.30))*amber*(.67+.33*mortar)*(1-.67*saturate(contact));
                            lit+=hot*diffuse*.105+float3(.67,.34,.15)*spec;
                        }
                        else
                        {
                            float grout=step(.955,frac(tex.x*.87+floor(tex.y*.87)*.5))+step(.955,frac(tex.y*.87));
                            lit=(stone*float3(.73,.26,.66)+float3(.095,.035,.13))*(1-.26*saturate(grout))*(1-.66*saturate(contact));
                            lit+=float3(.37,.14,.48)*spec+hot*diffuse*.11;
                        }
                    }
                    else lit=lerp(lit,i.color.rgb*(.52+.59*saturate(dot(n,normalize(float3(-.3,.8,.4))))),.63);
                    if (_Ground>.5 && _VistaReady>.5)
                    {
                        float3 sight=normalize(i.local-eye);
                        float2 uv=float2(.5+atan2(sight.z,sight.x)/6.2831853,.5+asin(clamp(sight.y,-1,1))/3.1415926);
                        float3 distanceColor=tex2D(_Vista,uv).rgb;
                        if (_CutB>2.5)
                            distanceColor=lerp(dot(distanceColor,float3(.21,.72,.07)).xxx,distanceColor,.79)*float3(.91,.87,.95)+float3(.008,.006,.033);
                        float3 light=(_CutB<1.5)?float3(.49,.63,.80):(_CutB>2.5?float3(.90,.77,.74):float3(.59,.52,.52));
                        return float4(lerp(lit*light,distanceColor,smoothstep(2.4,9.0,length(i.local.xz))),1);
                    }
                    return float4(lerp(lit,_CutB<1.5 ? float3(.091,.16,.225) : float3(.061,.026,.10),fog*.55),1);
                }
                return float4(lerp(lit,_FogTint.rgb,fog),1);
            }
            ENDCG
        }
    }
}
