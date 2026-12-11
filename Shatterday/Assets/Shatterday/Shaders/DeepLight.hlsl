// Light in the deep (pass 90), for Toon.shader's lit pass. The globals are set by Scripts/Visual/DeepLight.cs:
//  - Pip's lantern: a warm pool on the rock round Pip that falls off into the dark;
//  - the shade gets cooler and darker the deeper the rock lies;
//  - the way out (the mouth of the shaft or tunnel Pip is in) is a soft cool light, and blazes in a sun sneeze;
//  - the nearest ore clusters are small coloured lights.
// _DeepLight.y is 0 outside a shift and under -deeplight-off: then every term here is off and the lantern is the old one.
// _DeepLight.w is 1 everywhere but under -deeplight-off: near shaded rock keeps its shadows (NearShadeK).
#ifndef SHATTERDAY_DEEPLIGHT_INCLUDED
#define SHATTERDAY_DEEPLIGHT_INCLUDED

#define DEEP_ORE_LIGHTS 6

float4 _PipLampShape;                      // pool gain, beam gain, wrap, the share Pip and props take
float4 _DeepLight;                         // x = how deep Pip is (things with no depth field), y = on, z = sneeze flood,
                                           // w = near shade kept rich
float4 _SkyWindow;                         // the way out: xyz, w = reach (m)
half4 _SkyWindowCol;                       // rgb premultiplied, a = on
float4 _OreLight[DEEP_ORE_LIGHTS];         // xyz, w = reach (m)
half4 _OreLightCol[DEEP_ORE_LIGHTS];       // rgb premultiplied (0 = slot off)
float4 _OreLightBound;                     // a sphere round every lit ore light (w = 0: none)
half4 _SneezeSun;                          // extra sun on sunlit rock while the sun sneezes (rgb), a = on
float _SunFacetBias;                       // 1: the rock's facets don't shadow each other where the sun grazes (SunShadowPos)
float4 _CaveFog;                           // pass 100: x = start (m from the lens), y = length (m), z = strength, w = on
half4 _CaveFogCol;                         // the deep's haze (linear)
float4 _LampTail;                          // pass 100: x = reach (× the lantern's), y = gain (0 = off)

// 0 on the crust .. 1 deep. The terrain reads its own depth under the first surface, so a shaft is lighter near its
// mouth than at its foot in the same frame, and a tunnel (low baked occlusion) counts as most of the way down even in
// the crust; Pip, gems and loose rock take Pip's depth. Fades out from afar (the hub's and the ending's Grumble).
half DeepK(half depth, half ao, half fieldsOn, half far)
{
    half dTerrain = max(smoothstep(1.0h, 11.0h, depth), (1.0h - smoothstep(0.35h, 0.8h, ao)) * 0.75h);
    return lerp((half)_DeepLight.x, dTerrain, fieldsOn) * (1.0h - far) * (half)_DeepLight.y;
}

// The shade's colour by depth: cooler (toward teal-blue) and darker, but never black, so a frame always shows the place.
half3 DeepShade(half dk)
{
    return lerp(half3(1.0h, 1.0h, 1.0h), half3(0.13h, 0.25h, 0.42h), dk);
}

// Where the sun grazes the rock, the mesh's facets shadow each other. Since pass 91 the shading normal is smooth, but
// the 1 m triangles still lean, and the shadow map puts the ones leaning away from the sun in shadow: crisp dark diamonds
// and triangles on otherwise smooth rock, which read as dirt (pass 91, bot d1_s018). The terrain looks its sun shadow up
// a little toward the sun: about one facet's bump (12 cm) over the sun's height above the face, so the reach grows as
// the sun grazes (0.12 m face-on, 0.3 m at 24 degrees, at most 0.7 m). Only occluders further off than that cast:
// Pip, the Teacup, overhangs and ridges still do, Pip's contact shadow loses at most its first few centimetres on rock
// that faces the sun. Not Pip, props or gems; and off under -deeplight-off.
float3 SunShadowPos(float3 posWS, half3 n, half rockK)
{
    float3 l = _MainLightPosition.xyz;
    half ndl = dot(n, (half3)l);
    float reach = min(0.12 / max((float)ndl, 0.17), 0.7) * rockK * _SunFacetBias;
    return posWS + l * reach + (float3)n * (reach * 0.25);
}

// Near shaded rock keeps its shadows. Pass 89 found the milky lift on shade-side rock near the lens was not fog but
// the terrain's warm rim (a flat add, 8-12 levels on near faces) and the cool fill light (5-7). This says how much to
// hold them back: 1 on terrain near the lens that faces away from the sun or sits in shadow, 0 in sun, from afar, and
// on anything but the terrain (Pip keeps both).
half NearShadeK(half3 n, half3 sunDir, half sunReach, half far, half rockK)
{
    half sunLit = smoothstep(0.0h, 0.35h, dot(n, sunDir)) * sunReach;
    return (1.0h - sunLit) * saturate(1.0h - far * 2.0h) * rockK * (half)_DeepLight.w;
}

// The deep's floor: a dim cool light that no deep rock falls below, so a corner the lantern doesn't reach is a dark
// violet-blue, never black. Low baked occlusion, the cave floor and the deep shade multiply, and a tunnel roof behind
// Pip went 17% black (bot_10 d2_s038). Pass 90 only.
half3 DeepFloor(half dk)
{
    return half3(0.035h, 0.045h, 0.075h) * dk * (half)_DeepLight.y;
}

// The lantern's long, faint tail (pass 100): past the pool, the walls of a tunnel keep a little warm light for a few
// metres more, so their colour, strata and gems still read before the cave fog takes them (eval20: "tunnels are dark
// grey extruded slabs"). Weak, so the pool still reads against a dark base (pass 90).
half LampTail(float ld, half sunLit)
{
    if (_LampTail.y <= 0.001) return 0.0h;
    half t = saturate(1.0h - (half)(ld / max(_PipLamp.w * _LampTail.x, 0.1)));
    return t * t * (half)_LampTail.y * (1.0h - sunLit);
}

// Gentle depth fog in the deep (pass 100): past Pip's lantern, rock fades into a dark blue haze with distance from the
// lens, so a tunnel recedes into the dark ("add rim light and depth fog to tunnel walls", eval20). Not on sunlit rock:
// a shaft's mouth keeps the day.
half3 CaveFog(half3 col, float3 posWS, half sunReach)
{
    if (_CaveFog.w <= 0.001) return col;
    float d = distance(posWS, _WorldSpaceCameraPos);
    half f = (half)smoothstep(_CaveFog.x, _CaveFog.x + _CaveFog.y, d) * (half)(_CaveFog.z * _CaveFog.w) * (1.0h - sunReach);
    return lerp(col, _CaveFogCol.rgb, f);
}

// Pip's lantern. The shape comes from DeepLight.cs: (1.05, 1.1, 0.15, 0.35) is the lamp of passes 59-84.
// shade: how much the sun reaches this pixel (the beam and, from pass 90, the pool keep to the shade, or a sunlit crater
// floor wears an orange glow)
half3 LampLight(float3 posWS, half3 n, half sunLit, half rockK)
{
    if (_PipLampCol.a <= 0.001h) return 0;
    float3 lv = _PipLamp.xyz - posWS;
    float ld = length(lv);
    half fall = saturate(1.0h - (half)(ld / max(_PipLamp.w, 0.1)));
    float3 ldir = lv / max(ld, 1e-3);
    half wrap = (half)_PipLampShape.z;
    half lndl = saturate(dot(n, (half3)ldir) * (1.0h - wrap) + wrap);
    // the beam: where the lens looks, the lantern reaches further and pools on the wall ahead
    half cone = smoothstep(0.8h, 0.95h, (half)dot(-ldir, -UNITY_MATRIX_V[2].xyz));
    half beam = saturate(1.0h - (half)(ld / max(_PipLamp.w * 1.7, 0.1))) * lerp(1.0h, 0.2h, sunLit);
    half pool = fall * fall * (half)_PipLampShape.x * lerp(1.0h, 1.0h - 0.65h * sunLit, (half)_DeepLight.y);
    pool += LampTail(ld, sunLit);
    half lamp = lndl * (pool + cone * beam * beam * (half)_PipLampShape.y);
    return _PipLampCol.rgb * lamp * lerp((half)_PipLampShape.w, 1.0h, rockK);
}

// What the lantern lights: a third of the rock's hue swapped for its lightness, so the pool reads gold on the violet
// and teal deep bands (amber light times violet rock is pink; half and half read as beige mud). Pass 90 only.
half3 LampAlbedo(half3 albedo)
{
    return lerp(albedo, (half3)Luminance(albedo) * 1.2h, 0.35h * (half)_DeepLight.y);
}

// The lantern's glow in the air round Pip (pass 90): a little warm light that doesn't take the rock's colour, so the
// pool reads warm on the deep's teal and blue bands too (amber light on teal rock alone comes out grey)
half3 LampHaze(float3 posWS)
{
    if (_PipLampCol.a <= 0.001h || _DeepLight.y < 0.5) return 0;
    half fall = saturate(1.0h - (half)(distance(_PipLamp.xyz, posWS) / max(_PipLamp.w * 0.55, 0.1)));
    return _PipLampCol.rgb * (fall * fall * fall * 0.08h);
}

// The way out: light that gets in at the mouth of the shaft or tunnel round Pip, falling off down the hole. Cool sky
// light on a normal day; white-hot gold in a sun sneeze.
// In a sun sneeze, shade that is open to the sky and near the crust glows hot too (the light bounces in everywhere,
// not only down the one way out that WindowLight finds)
half3 SneezeBounce(half ao, half depth, half sunReach)
{
    if (_SneezeSun.a <= 0.001h) return 0;
    return _SneezeSun.rgb * (0.55h * smoothstep(0.3h, 0.9h, ao) * (1.0h - smoothstep(2.0h, 12.0h, depth)) * (1.0h - sunReach));
}

half3 WindowLight(float3 posWS, half3 n)
{
    if (_SkyWindowCol.a <= 0.001h) return 0;
    float3 lv = _SkyWindow.xyz - posWS;
    float ld = length(lv);
    half fall = saturate(1.0h - (half)(ld / max(_SkyWindow.w, 0.1)));
    half ndl = saturate(dot(n, (half3)(lv / max(ld, 1e-3))) * 0.7h + 0.3h);
    return _SkyWindowCol.rgb * ndl * fall * fall;
}

// Ore lights up the rock round it: the nearest crystal clusters, each a small point light in its ore's colour.
half3 OreLights(float3 posWS, half3 n)
{
    if (_OreLightBound.w <= 0.0) return 0;
    float3 bd = posWS - _OreLightBound.xyz;
    if (dot(bd, bd) > _OreLightBound.w * _OreLightBound.w) return 0;
    half3 sum = 0;
    UNITY_UNROLL for (int k = 0; k < DEEP_ORE_LIGHTS; k++)
    {
        float4 L = _OreLight[k];
        float3 lv = L.xyz - posWS;
        float d = length(lv);
        half fall = saturate(1.0h - (half)(d / max(L.w, 0.1)));
        half ndl = saturate(dot(n, (half3)(lv / max(d, 1e-3))) * 0.6h + 0.4h);
        sum += _OreLightCol[k].rgb * (fall * fall * ndl);
    }
    return sum;
}

#endif
