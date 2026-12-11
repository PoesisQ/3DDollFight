Shader "DollFight/ArenaVista"
{
    Properties { _MainTex("Horizon",2D)="black"{} }
    SubShader { Tags {"Queue"="Background+25"} Cull Off ZWrite Off
        Pass { CGPROGRAM
        #pragma vertex vert
        #pragma fragment frag
        #include "UnityCG.cginc"
        sampler2D _MainTex;
        struct V { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; float distance:TEXCOORD1; };
        V vert(appdata_base i){V o;o.pos=UnityObjectToClipPos(i.vertex);o.uv=i.texcoord.xy;o.distance=length(UnityObjectToViewPos(i.vertex));return o;}
        float4 frag(V i):SV_Target
        {
            // Aerial and overhead shots see beyond the panorama. Extend the adjoining
            // strip and soften its detail toward each pole, keeping the horizon intact.
            float edge = saturate(i.uv.y);
            float cap = i.uv.y - edge;
            float2 uv = float2(i.uv.x, edge - .16 * cap);
            float3 color = tex2Dbias(_MainTex, float4(uv, 0, 6 * abs(cap))).rgb;
            float depth = i.distance * unity_FogParams.x;
            float haze = .55 * (1 - exp2(-depth*depth));
            return float4(lerp(color*.86, unity_FogColor.rgb, haze),1);
        }
        ENDCG }
    }
}
