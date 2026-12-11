// SPDX-License-Identifier: MIT
Shader "Gaussian Splatting/Debug/Render Points"
{
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" }

        Pass
        {
            ZWrite On
            Cull Off
            
CGPROGRAM
#pragma vertex vert
#pragma fragment frag
#pragma require compute
#pragma use_dxc

#include "GaussianSplatting.hlsl"

struct v2f
{
    half3 color : TEXCOORD0;
    float4 vertex : SV_POSITION;
};

float _SplatSize;
float4x4 _SplatMatrixVP;
float2 _SplatScreenSize;

v2f vert (uint vtxID : SV_VertexID, uint instID : SV_InstanceID)
{
    v2f o;
    uint splatIndex = instID;

    float3 centerWorldPos = LoadSplatPos(splatIndex);
    centerWorldPos = mul(unity_ObjectToWorld, float4(centerWorldPos,1)).xyz;
    float4 tint;
    centerWorldPos += SplatImpactOffset(splatIndex, centerWorldPos, tint);

    float4 centerClipPos = mul(_SplatMatrixVP, float4(centerWorldPos, 1));

    o.vertex = centerClipPos;
	uint idx = vtxID;
    float2 quadPos = float2(idx&1, (idx>>1)&1) * 2.0 - 1.0;
    o.vertex.xy += (quadPos * _SplatSize / _SplatScreenSize) * o.vertex.w;

    half3 color = saturate(LoadSplatBaseColor(splatIndex));
    if (_ContactCasterCount > 0)
    {
        SplatData splat = (SplatData)0;
        LoadSplatGeometry(splatIndex, splat);
        color *= SplatContactVisibility(centerWorldPos, CalcMatrixFromRotationScale(splat.rot, splat.scale), (float3x3)unity_ObjectToWorld);
    }
    o.color.rgb = color * (1 - .65 * saturate(tint.a)) + tint.rgb;
    FlipProjectionIfBackbuffer(o.vertex);
    return o;
}

half4 frag (v2f i) : SV_Target
{
    return half4(i.color.rgb, 1);
}
ENDCG
        }
    }
}
