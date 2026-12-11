#ifndef DOLLFIGHT_WET_SURFACE
#define DOLLFIGHT_WET_SURFACE

float WaterHash(float2 cell)
{
    float3 p = frac(cell.xyx * float3(.1031, .1030, .0973));
    p += dot(p, p.yzx + 33.33);
    return frac((p.x + p.y) * p.z);
}

float WaterNoise(float2 p)
{
    float2 cell = floor(p), f = frac(p);
    f = f * f * (3 - 2 * f);
    return lerp(lerp(WaterHash(cell), WaterHash(cell + float2(1,0)), f.x),
                lerp(WaterHash(cell + float2(0,1)), WaterHash(cell + 1), f.x), f.y);
}

float WetCoverage(float2 p)
{
    float field = .65 * WaterNoise(p * .83) + .25 * WaterNoise(p * 2.7) + .1 * WaterNoise(p * 8.1);
    return smoothstep(.31, .63, field);
}

// GGX distribution with correlated Smith visibility. Limit sub-pixel hot spots.
float SurfaceGGX(float3 n, float3 v, float3 l, float rough)
{
    float3 h = normalize(l + v + 1e-6);
    float nh = saturate(dot(n,h)), nl = saturate(dot(n,l)), nv = saturate(dot(n,v));
    float a2 = pow(rough, 4), d = nh * nh * (a2 - 1) + 1;
    float visibility = .5 / max(.001, nl * sqrt(nv * nv * (1-a2) + a2) + nv * sqrt(nl * nl * (1-a2) + a2));
    return min(12, nl * visibility * a2 / max(1e-8, UNITY_PI * d * d));
}

// A strip emitter is narrow across its axis and broad along it in reflection space.
float StripReflection(float3 reflected, float3 towardsLight)
{
    float3 axis = normalize(towardsLight);
    float3 across = normalize(cross(float3(0,1,0), axis));
    float u = dot(reflected, across), v = dot(reflected, cross(axis, across));
    return saturate(dot(reflected,axis)) * exp(-u*u*290 - v*v*12);
}
#endif
