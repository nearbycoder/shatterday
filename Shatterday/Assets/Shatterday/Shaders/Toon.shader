// Shatterday chunky toon shader (URP 17 / Unity 6).
// - Banded (cel) main light with soft rim light, additional lights (Forward and Forward+)
// - Optional vertex colours (terrain): RGB = albedo, A = emission mask
// - Emission colour for glowing props
Shader "Shatterday/Toon"
{
    Properties
    {
        _BaseColor ("Base Color", Color) = (1,1,1,1)
        [Toggle(_VERTEX_COLOR)] _UseVertexColor ("Use Vertex Color", Float) = 0
        _EmissionColor ("Emission Color", Color) = (0,0,0,0)
        _VertexEmission ("Vertex Emission Strength", Float) = 2.2
        _OreFlecks ("Ore Flecks (terrain)", Range(0,1)) = 0
        _Cutaway ("Tunnel Cut-away (terrain)", Range(0,1)) = 0
        _ShadowTint ("Shadow Tint", Color) = (0.42,0.36,0.62,1)
        _Bands ("Light Bands", Range(1,6)) = 3
        _RimColor ("Rim Color", Color) = (1,0.86,0.75,1)
        _RimPower ("Rim Power", Range(0.5,8)) = 3
        _RimStrength ("Rim Strength", Range(0,1)) = 0.35
        _Alpha ("Alpha", Range(0,1)) = 1
        _FresnelAlpha ("Glass: extra alpha at grazing angles", Range(0,1)) = 0
        _FogStrength ("Depth Fog Strength", Range(0,1)) = 1
        _RockDetail ("Rock Detail (terrain)", Range(0,1)) = 0
        _BakedAO ("Baked AO in UV0.x (terrain)", Range(0,1)) = 0
        _Fade ("Occluder Fade (alpha, transparent clone)", Range(0,1)) = 1
        _OutlineWidth ("Ink Outline Width (px, 0 = off)", Range(0,4)) = 0
        _NearFade ("Dither away within this distance of the lens (m, 0 = off)", Float) = 0
        _NearShrink ("Near fade by shrinking: 0 dither, 1 toward the UV2 anchor (xyz, w = radius), 2 toward the object origin", Float) = 0
        _ViewBias ("Pull toward the camera (m, at most 1% of the distance): decals laid over bumpy rock", Float) = 0
        _FarShrink ("Shrink into the anchor beyond this distance (m, 0 = off; needs _NearShrink 1)", Float) = 0
        _Debris ("Loose rock: lit like the rock round it (sky fill, full lamp, dig glow)", Float) = 0
        _Crystal ("Gem facets: hard glints from the sun and Pip's lamp", Float) = 0
        _LinearVertexColor ("Vertex colours are already linear (particle systems convert them)", Float) = 0
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src Blend", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst Blend", Float) = 0
        [Enum(Off,0,On,1)] _ZWrite ("ZWrite", Float) = 1
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        LOD 200

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            half4 _EmissionColor;
            half _VertexEmission;
            half _OreFlecks;
            half _Cutaway;
            half4 _ShadowTint;
            half _Bands;
            half4 _RimColor;
            half _RimPower;
            half _RimStrength;
            half _Alpha;
            half _FogStrength;
            half _RockDetail;
            half _BakedAO;
            half _Fade;
            half _OutlineWidth;
            half _NearFade;
            half _FresnelAlpha;
            half _NearShrink;
            float _ViewBias;
            float _FarShrink;
            half _Debris;
            half _Crystal;
            half _LinearVertexColor;
        CBUFFER_END

        // Tunnel cut-away (set by ThirdPersonCamera): terrain between the camera and Pip is dissolved
        // so the camera can stay back in narrow tunnels. _CutCam.xyz = camera, .w = on (0..1 blend);
        // _CutPip.xyz = Pip's chest, .w = cut radius at the camera end.
        float4 _CutCam;
        float4 _CutPip;

        // Loose things the lens can reach (crystal clusters, scatter rocks, pebbles, shed chunks) shrink smoothly into
        // their own base as it nears them. They used to dissolve in a screen-door dither, which with no TAA read as a
        // rendering fault (eval10). Every pass calls this, so shadows and depth agree with the colour.
        float3 NearShrinkWS(float3 posWS, float4 anchor)
        {
            // a decal over bumpy rock (the Grumble's cracks) slides toward the lens a little, so the bumps it spans
            // don't cut it into stripes; every pass calls this, so depth and colour agree
            if (_ViewBias > 0.0)
            {
                float3 toCam = _WorldSpaceCameraPos - posWS;
                float dcam = length(toCam);
                posWS += toCam / max(dcam, 1e-3) * min(_ViewBias, dcam * 0.01);
            }
            if (_NearShrink < 0.5h || _NearFade <= 0.001h) return posWS;
            float3 aWS; float rad;
            if (_NearShrink > 1.5h)
            {
                aWS = TransformObjectToWorld(float3(0, 0, 0));
                rad = length(float3(UNITY_MATRIX_M._m00, UNITY_MATRIX_M._m10, UNITY_MATRIX_M._m20)) * 0.5;
            }
            else { aWS = TransformObjectToWorld(anchor.xyz); rad = anchor.w; }
            float dc = distance(aWS, _WorldSpaceCameraPos) - rad;
            float k = saturate((dc - _NearFade * 0.3) / (_NearFade * 0.7));
            // ...and anything that would grow through the hero's helmet (only when it truly overlaps: a vein Pip is
            // about to dig must stay in full view)
            if (_CutPip.w > 0.0) k = min(k, saturate((distance(aWS, _CutPip.xyz) - rad - 0.1) / 0.45));
            // ...and small loose things far off (ore crystal clusters) fold away: from orbit each cluster was a
            // two-pixel white fleck, and hundreds of them read as "random blotches" on the hero rock (eval14)
            if (_FarShrink > 0.0) k = min(k, saturate((_FarShrink - dc) / (_FarShrink * 0.35)));
            k = k * k * (3.0 - 2.0 * k);
            return aWS + (posWS - aWS) * k;
        }

        // global look settings (SceneDressing): depth fog colour + (start, end, max), asteroid centre for "up"
        half4 _SDFogColor;
        float4 _SDFog;
        float4 _GrumbleCenter;

        half3 ApplyDepthFog(half3 col, float3 posWS)
        {
            float d = distance(posWS, _WorldSpaceCameraPos);
            half f = saturate((d - _SDFog.x) / max(1.0, _SDFog.y - _SDFog.x)) * _SDFog.z * _FogStrength;
            return lerp(col, _SDFogColor.rgb, f);
        }

        // world pulses (set by FX): rings of light that sweep over every surface they pass, so the scanner and a
        // blast read on whatever is in view (a wall in your face included), plus a warm glow where the tool bites.
        // _PulseN.xyz = centre, .w = ring radius (m); _PulseColN.rgb = colour, .a = strength (0 = off)
        float4 _Pulse0, _Pulse1, _DigGlow;
        half4 _PulseCol0, _PulseCol1, _DigGlowCol;
        // Pip's headlamp (set by ShiftController): .xyz = lamp, .w = reach (m); colour rgb premultiplied, a = on
        float4 _PipLamp;
        half4 _PipLampCol;
        // the finale: the inside of the rock glows like a molten core where the Grumble breaks apart
        half4 _CapGlow;
        // fresh cuts (FX.DigScar): xyz = bite centre, w = radius; S.x = strength (fades over ~30 s), S.y = new-bite flare
        float4 _DigScar[12];
        float4 _DigScarS[12];
        half _DigFlareOn;           // strongest live flare (FX); 0 skips the scar loop
        float4 _DigScarBound;       // a sphere round every live scar (FX): pixels outside it skip the loop

        half Ring(float3 p, float4 pulse, half width, half trail, half trailWeight)
        {
            float d = distance(p, pulse.xyz);
            half front = 1.0h - smoothstep(0.0h, width, (half)abs(d - pulse.w));
            half behind = (half)step(d, pulse.w) * (1.0h - smoothstep(0.0h, trail, (half)(pulse.w - d)));
            return front + behind * trailWeight;
        }

        half3 Pulses(float3 p, half oreMask)
        {
            half3 e = 0;
            // ore lights up as the scan passes over it
            if (_PulseCol0.a > 0.001h) e += _PulseCol0.rgb * _PulseCol0.a * Ring(p, _Pulse0, 0.7h, 4.0h, 0.1h) * (1.0h + oreMask * 7.0h);
            if (_PulseCol1.a > 0.001h) e += _PulseCol1.rgb * _PulseCol1.a * Ring(p, _Pulse1, 0.7h, 2.5h, 0.22h);
            if (_DigGlowCol.a > 0.001h)
            {
                // (tight and a little weaker: with dust and bloom a wide warm glow made every crater "an orange glow")
                half g = 1.0h - smoothstep(0.0h, (half)_DigGlow.w, (half)distance(p, _DigGlow.xyz));
                e += _DigGlowCol.rgb * _DigGlowCol.a * g * g * g * 0.8h;
            }
            return e;
        }

        // ── fresh cuts (FX.DigScar) ──
        // Every bite leaves a mark for a few seconds: its hollow a shade darker, and a hot heart that cools from
        // white-orange to a dull red ember over a second. (A half-second warm tint alone left no mark in the film:
        // "each hit is a tiny yellow spark", eval18.) No ring at the rim: the bite's sphere crosses untouched rock
        // there, and a dozen recent rims stacked into "ring smears" (eval12/13, and again in pass 83's first try).
        // _DigScarS.x = fresh (1 -> 0 over ~3.5 s), .y = hot (1 -> 0 over ~1.1 s)
        half3 DigScars(float3 pw, half3 albedo, out half3 emit)
        {
            emit = 0;
            if (_DigFlareOn <= 0.001h) return albedo;
            // marks now last seconds, not half a second, so the loop is live most of the time while Pip digs: only
            // the pixels near the recent bites run it
            float3 bd = pw - _DigScarBound.xyz;
            if (dot(bd, bd) > _DigScarBound.w * _DigScarBound.w) return albedo;
            half hollow = 0.0h, hot = 0.0h;
            UNITY_LOOP for (int si = 0; si < 12; si++)
            {
                float4 sc = _DigScar[si];
                float4 ss = _DigScarS[si];
                if (sc.w <= 0.0 || max(ss.x, ss.y) <= 0.001) continue;
                float sd = distance(pw, sc.xyz);
                if (sd > sc.w + 0.3) continue;
                half fr = (half)ss.x;
                hollow = max(hollow, (1.0h - smoothstep((half)(sc.w * 0.3), (half)(sc.w * 0.95), (half)sd)) * fr);
                hot = max(hot, (1.0h - smoothstep((half)(sc.w * 0.08), (half)(sc.w * 0.42), (half)sd)) * (half)ss.y);
            }
            albedo *= 1.0h - hollow * 0.3h;
            // the ember cools: white-orange when struck, a dull red glow a second later. Small and under the bloom
            // threshold: on top of the dig glow and the lamp, a wider, brighter one bloomed into a peach blob in tunnels
            emit = lerp(half3(0.55h, 0.1h, 0.04h), half3(1.0h, 0.62h, 0.3h), hot) * hot * 0.45h;
            return albedo;
        }

        // cheap value noise for procedural rock detail (no textures)
        float Hash31(float3 p) { p = frac(p * 0.1031); p += dot(p, p.yzx + 33.33); return frac((p.x + p.y) * p.z); }
        float VNoise(float3 p)
        {
            float3 i = floor(p); float3 f = frac(p); f = f * f * (3.0 - 2.0 * f);
            float n000 = Hash31(i), n100 = Hash31(i + float3(1,0,0)), n010 = Hash31(i + float3(0,1,0)), n110 = Hash31(i + float3(1,1,0));
            float n001 = Hash31(i + float3(0,0,1)), n101 = Hash31(i + float3(1,0,1)), n011 = Hash31(i + float3(0,1,1)), n111 = Hash31(i + float3(1,1,1));
            return lerp(lerp(lerp(n000, n100, f.x), lerp(n010, n110, f.x), f.y), lerp(lerp(n001, n101, f.x), lerp(n011, n111, f.x), f.y), f.z);
        }

        // returns how close this pixel is to the rim of the cut (0..1) so the lit pass can draw a clean edge
        half CutawayClip(float3 posWS, float4 positionCS)
        {
            // props the lens can pass into (crystal clusters, loose rocks, debris) dissolve in a screen-door dither
            // as it nears them, instead of filling the frame with flat slabs (every pass calls this, so depth agrees)
            if (_NearFade > 0.001h && _NearShrink < 0.5h)
            {
                float dc = distance(posWS, _WorldSpaceCameraPos);
                float k = saturate((dc - _NearFade * 0.45) / (_NearFade * 0.55));
                // ...and round Pip, so a crystal cluster never grows through the hero's helmet
                if (_CutPip.w > 0.0) k = min(k, saturate((distance(posWS, _CutPip.xyz) - 0.75) / 0.6));
                float ign = frac(52.9829189 * frac(dot(positionCS.xy, float2(0.06711056, 0.00583715))));
                clip(k - ign - 0.002);
            }
            if (_Cutaway < 0.5h || _CutCam.w < 0.01) return 0;
            float3 a = _CutCam.xyz;
            float3 ab = _CutPip.xyz - a;
            float t = dot(posWS - a, ab) / max(dot(ab, ab), 1e-4);
            if (t > 0.95) return 0;                                  // never cut the rock Pip stands in, or beyond
            t = saturate(t);
            float d = distance(posWS, a + ab * t);
            float r = lerp(_CutPip.w, 0.75, t) * _CutCam.w;         // wide at the camera, narrow near Pip
            clip(d - r);
            return (half)(1.0 - saturate((d - r) / 0.18)) * (half)saturate(_CutCam.w * 2.0);
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local _VERTEX_COLOR
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/AmbientOcclusion.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                half4  color      : COLOR;
                float2 uv         : TEXCOORD0;
                float2 uv1        : TEXCOORD1;
                float4 uv2        : TEXCOORD2;   // near-shrink anchor (object space) + radius
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                half4  color      : TEXCOORD2;
                half   fog        : TEXCOORD3;
                float2 aoMat      : TEXCOORD4;   // terrain: baked occlusion, material id
                float2 bary       : TEXCOORD5;   // terrain: distance to the facet's edges
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings vert (Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                float3 posWS = NearShrinkWS(TransformObjectToWorld(v.positionOS.xyz), v.uv2);
                o.positionCS = TransformWorldToHClip(posWS);
                o.positionWS = posWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                #if defined(_VERTEX_COLOR)
                    // vertex colours are authored in sRGB (Color32 palette); convert for linear lighting
                    #if defined(UNITY_COLORSPACE_GAMMA)
                    o.color = v.color;
                    #else
                    // (a particle system hands its colours over already linear: converting them again squared every
                    // chip's colour, and mid-tone rock came out near-black, eval16-18 "dark chips")
                    o.color = half4(_LinearVertexColor > 0.5h ? v.color.rgb : SRGBToLinear(v.color.rgb), v.color.a);
                    #endif
                    o.aoMat = _BakedAO > 0.5h ? v.uv : float2(1, 0);
                    o.bary = v.uv1;
                #else
                    o.color = half4(1,1,1,0);
                    o.aoMat = float2(1, 0);
                    o.bary = float2(1, 1);
                #endif
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            // far away a facet is a few pixels wide and the hard bands flip from triangle to triangle, which
            // read as photo noise on the distant Grumble: the band edge softens with distance (set in frag)
            static half gBandSoft;
            half Band(half x)
            {
                half b = max(1.0h, _Bands);
                half bx = saturate(x) * b;
                half fl = floor(bx);
                half w = max(gBandSoft, 0.001h);
                return (fl + smoothstep(0.5h - w, 0.5h + w, bx - fl)) / b;
            }

            half3 ShadeLight(Light light, half3 albedo, half3 n)
            {
                half ndl = dot(n, light.direction) * 0.5h + 0.5h;      // half-lambert for soft toy look
                // band the light, but keep the shadow edge as a clean soft ramp: banding the filtered
                // shadow term turns its PCF noise into stipple
                half sh = smoothstep(0.2h, 0.8h, light.shadowAttenuation) * light.distanceAttenuation;
                half lit = Band(ndl) * sh;
                half3 shadowCol = albedo * lerp((half3)Luminance(_ShadowTint.rgb), _ShadowTint.rgb, 0.55h);
                return lerp(shadowCol, albedo, lit) * light.color;
            }

            half4 frag (Varyings i, FRONT_FACE_TYPE isFront : FRONT_FACE_SEMANTIC) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                half cutRim = CutawayClip(i.positionWS, i.positionCS);
                // terrain seen from inside (the camera drops culling while it cuts a window or sits near a wall):
                // the far side of the shell is drawn as a solid cross-section of rock, so the stars never show
                // through the walls of a cut-away and a lens in a wall sees rock, not the sky behind it
                if (_Cutaway > 0.5h && !IS_FRONT_VFACE(isFront, true, false))
                {
                    // the section is the rock's own colour, darker and grained, with a lit rim where the cut ends
                    // (a flat dark purple read as "half the screen empty void", eval11 d5_s059 / d4_s050)
                    half grain = 0.8h + 0.32h * (half)VNoise(i.positionWS * 0.9) + 0.1h * (half)VNoise(i.positionWS * 3.1);
                    half3 rockc = _BaseColor.rgb * i.color.rgb * 0.46h * grain;
                    half3 capc = lerp(rockc, rockc * 1.7h + half3(0.1h, 0.07h, 0.04h), cutRim);
                    // the finale's molten core: veined and uneven, hottest in the seams (a flat orange read as
                    // "large flat, unlit orange planes")
                    if (_CapGlow.a > 0.001h)
                    {
                        half vein = VNoise(i.positionWS * 0.35);
                        half hot = smoothstep(0.35h, 0.75h, vein) * 0.8h + 0.2h * VNoise(i.positionWS * 1.3);
                        capc += _CapGlow.rgb * lerp(0.25h, 1.4h, hot) + half3(0.25h, 0.18h, 0.08h) * hot * hot;
                    }
                    return half4(ApplyDepthFog(capc, i.positionWS), 1);
                }
                half far = saturate((distance(i.positionWS, _WorldSpaceCameraPos) - 30.0) / 70.0);
                // (0.42 smeared the far terminator into watercolour, eval16 "smeary"; 0.3 still hides per-facet flips)
                gBandSoft = far * 0.3h;
                half3 n = normalize(i.normalWS);
                half3 albedo = _BaseColor.rgb * i.color.rgb;
                half ao = saturate(i.aoMat.x);
                float3 radialUp = normalize(i.positionWS - _GrumbleCenter.xyz);
                // the finale's broken faces (material 250) are molten core, not crust: no grit, facets or far-off calming
                // (calming turned the core peach and left its ore cells orange: "blocky orange camo")
                half core = step(249.5h, (half)i.aoMat.y) * step(0.5h, _RockDetail);
                half3 digEmit = 0;
                if (_RockDetail > 0.5h && core < 0.5h)
                {
                    // rock: big soft mottling + fine grit + strata rings around the core, varied per material
                    // uv0.y = material id + the facet's brightness jitter in its fraction (0-0.9 -> x0.91-1.09):
                    // full strength up close for the chiselled look, gone from far away (the hub window, the title),
                    // where per-facet jitter on sub-metre facets read as high-frequency noise
                    float mid = floor(i.aoMat.y + 0.001);
                    half jit = 0.91h + (half)(frac(i.aoMat.y) / 0.9) * 0.18h;
                    albedo *= lerp(jit, 1.0h, saturate((distance(i.positionWS, _WorldSpaceCameraPos) - 30.0) / 45.0));
                    float3 pw = i.positionWS;
                    float camD = distance(pw, _WorldSpaceCameraPos);
                    half mott = VNoise(pw * 0.11 + mid * 7.3);
                    half grit = lerp(VNoise(pw * 1.7 + mid * 3.1), 0.5h, far);     // fine grit aliases far away
                    float rad = length(pw - _GrumbleCenter.xyz);
                    half wall = 1.0h - abs(dot(n, (half3)radialUp));
                    half isOre = step(6.5h, mid);
                    half isPad = step(5.5h, mid) * (1.0h - isOre);
                    // (a 6% speck from a third noise lookup went: the strata and crevices carry the near detail now)
                    half k = (0.9h + mott * 0.16h) * (0.88h + grit * 0.22h);
                    albedo *= lerp(k, 1.0h, isOre * 0.6h);
                    // strata: the crust is laid down in layers round the core, about 60 cm thick, wavy and ragged-edged,
                    // each one of three tones (the darker ones a touch cooler) with a dark seam under it. Walls show them:
                    // crater sides, dig pits, tunnel walls, cliffs. Up close only, so from orbit they never draw the
                    // concentric discs of eval1. (A thin 18% line every 5 m read as "no material work", eval16.)
                    half strataK = smoothstep(0.3h, 0.75h, wall) * (1.0h - smoothstep(30.0h, 60.0h, (half)camD)) * (1.0h - isOre) * (1.0h - isPad);
                    float lay = rad * 1.6 + mott * 3.2 + grit * 0.28;
                    float layW = fwidth(lay);                       // (outside the branch: derivatives need uniform flow)
                    if (strataK > 0.001h)
                    {
                        float li = floor(lay);
                        half lh = (half)frac(li * 0.7548777 + mid * 0.5698403 + frac(li * 0.1313) * 3.7);
                        half tone3 = lh < 0.4h ? 1.0h : (lh < 0.72h ? 0.78h : 0.6h);
                        half3 layc = tone3 * lerp(half3(1.0h, 1.0h, 1.0h), half3(0.94h, 0.95h, 1.07h), (1.0h - tone3) * 2.5h);
                        float lf = frac(lay);
                        half seam = 1.0h - (half)smoothstep(0.0, 0.09 + layW, lf);
                        albedo *= lerp(half3(1.0h, 1.0h, 1.0h), layc * (1.0h - seam * 0.5h), strataK);
                    }
                    // creases and the floors of pits close by sit in a cool dark: the baked occlusion paints them
                    // (near only: from far away dimples read as "star-shaped notches", eval14)
                    half crev = (1.0h - smoothstep(0.42h, 0.93h, ao)) * (1.0h - smoothstep(25.0h, 50.0h, (half)camD));
                    albedo *= lerp(half3(1.0h, 1.0h, 1.0h), half3(0.74h, 0.72h, 0.86h), crev);
                    // a new bite stays a shade darker for a few seconds, its heart cooling from hot to an ember.
                    // (Fresh cuts once kept a pale lip ring for half a minute; in a tunnel every bite's sphere crossed
                    // the walls, and a dozen of them stacked into ghost rings over everything: eval12/13 "ring
                    // smears". The mesher's wear tint marks broken rock after that.)
                    albedo = DigScars(pw, albedo, digEmit);       // a fresh bite's hollow and hot heart (FX)
                    // chiselled facets: a crisp light edge along each quad (pixel-width, fades with distance)
                    float e = min(i.bary.x, i.bary.y);
                    float w = fwidth(e) * 1.6;
                    half edge = (1.0h - smoothstep(0.0, w, e)) * saturate(1.0 - distance(pw, _WorldSpaceCameraPos) / 45.0);
                    albedo = lerp(albedo, albedo * 1.12h + 0.01h, edge * 0.18h);
                    // the landing pad (material 6) is built, not grown: riveted deck plates on top and
                    // hazard stripes down its sides, so the undiggable part reads as a structure
                    // "orbit": the hub's dome camera and the ending see the near side of the rock from 90-100 m
                    half orbit = saturate((camD - 60.0) / 40.0);
                    if (isPad > 0.5h)
                    {
                        // the deck-plate seams fade with distance: from the hub the grid of a bright 7 m pad aliased into
                        // "a pixelated bright square" on the Grumble's cheek (eval16 11_grumble_face)
                        half3 g = (half3)abs(frac(pw / 1.35) - 0.5);
                        half seam = smoothstep(0.455h, 0.49h, max(g.x, max(g.y, g.z))) * (1.0h - smoothstep(25.0h, 55.0h, (half)camD));
                        half side = smoothstep(0.3h, 0.55h, wall);
                        half band = step(0.5h, frac((pw.x + pw.y + pw.z) * 0.38));
                        half3 hazard = lerp(half3(0.2h, 0.19h, 0.22h), half3(0.98h, 0.72h, 0.24h), band);
                        albedo = lerp(albedo * (1.0h - seam * 0.35h), hazard, side * 0.9h * (1.0h - orbit));
                        albedo *= lerp(1.0h, 0.58h, saturate((camD - 50.0) / 40.0));
                    }
                    // sun-kissed tops: faces that look "up" off the asteroid are a touch warmer and lighter
                    half top = saturate(dot(n, radialUp));
                    albedo = lerp(albedo, albedo * half3(1.12h, 1.06h, 0.96h), top * top * (1.0h - isOre));
                    // seen from space (title, hub window, the face), the many rock hues blur into camouflage:
                    // far away the crust settles toward clean tones, lilac flanks and peach tops, keeping its brightness,
                    // so the asteroid reads as one sculpted rock. From orbit it settles further (a 40% remnant of the
                    // province and vein tints read as "watercolour stains", eval16) and ore calms all the way (its cells
                    // were the hero's "blue blotches", eval14). The pad joins in from 50 m.
                    half calmK = saturate((camD - 35.0) / 55.0) * lerp(0.6h, 0.9h, orbit) * (1.0h - isOre * 0.5h * (1.0h - orbit))
                               * (1.0h - isPad * (1.0h - saturate((camD - 50.0) / 40.0)));
                    // (from orbit the flank tone leans rose: lilac flanks against peach tops on every bump read as
                    // mottled watercolour at the hub's 90 m)
                    half3 flank = lerp(half3(0.74h, 0.62h, 0.80h), half3(0.84h, 0.66h, 0.72h), orbit * 0.6h);
                    half3 tone = lerp(flank, half3(0.98h, 0.78h, 0.64h), smoothstep(0.25h, 0.85h, top));
                    half lum = dot(albedo, half3(0.3h, 0.59h, 0.11h));
                    // dark rock (worn crater floors, the deep layers) settles toward a cool violet, not a dark peach:
                    // dark peach is brown, and craters read as "burn smudges" from orbit (eval16)
                    tone = lerp(half3(0.58h, 0.52h, 0.82h), tone, smoothstep(0.08h, 0.3h, lum));
                    half3 calm = tone * (lum / dot(tone, half3(0.3h, 0.59h, 0.11h)));
                    albedo = lerp(albedo, calm, calmK);
                }
                float4 shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                AmbientOcclusionFactor ssao = (AmbientOcclusionFactor)0;
                ssao.directAmbientOcclusion = 1; ssao.indirectAmbientOcclusion = 1;
                #if defined(_SCREEN_SPACE_OCCLUSION)
                    ssao = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(i.positionCS));
                #endif
                // caves and tunnels: baked occlusion darkens both the sun and the sky light. A ramp, not a cube: ao^3
                // took a cell in a shallow dimple (ao 0.8) to half light, so every little pit on open ground was a
                // dark triangle ("star-shaped dark notches", and from orbit a sponge of pockmarks: eval14). Real
                // tunnels (ao under 0.35) stay as dark as before.
                // (rock: deep tunnels go darker than they did, 0.25 -> 0.16, so the lamp's pool reads against them;
                // eval17 "caves are lit the same flat purple as the surface")
                // (from far off a pit is a shaded bowl, not a black hole: the floor rises toward half light, or each
                // crater on the hub's Grumble was a dark "burn smudge")
                half cave = smoothstep(0.2h, 0.85h, ao);
                half caveFloor = lerp(lerp(0.25h, 0.16h, _RockDetail), 0.5h, far * far * _RockDetail);
                half3 col = ShadeLight(mainLight, albedo, n) * lerp(caveFloor, 1.0h, cave) * ssao.directAmbientOcclusion;

                // ambient (spherical harmonics) keeps caves readable, but much dimmer deep inside
                col += albedo * SampleSH(n) * 0.42h * lerp(0.12h, 1.0h, ao * ao) * ssao.indirectAmbientOcclusion;
                half hemi = dot(n, (half3)radialUp) * 0.5h + 0.5h;
                col += albedo * lerp(half3(0.05h, 0.045h, 0.06h), half3(0.13h, 0.125h, 0.12h), hemi) * lerp(0.25h, 1.0h, ao) * _RockDetail;

                // the headlamp: a warm lantern with a toy-like falloff (an inverse-square point light was a tenth as
                // bright 3 m out, so tunnels stayed purple murk). Smooth, not banded: in a crater the bands drew
                // concentric rings round Pip that read as ghost arcs over the ground (eval12 d1_s011, d1_s020)
                if (_PipLampCol.a > 0.001h)
                {
                    float3 lv = _PipLamp.xyz - i.positionWS;
                    float ld = length(lv);
                    half fall = saturate(1.0h - (half)(ld / max(_PipLamp.w, 0.1)));
                    // more directional than before (0.6/0.4 wrapped light round every wall into one flat purple):
                    // with the lamp just behind the lens, walls facing you light up and grazing ones fall dark,
                    // so a tunnel shows its shape
                    float3 ldir = lv / max(ld, 1e-3);
                    half lndl = saturate(dot(n, (half3)ldir) * 0.85h + 0.15h);
                    // ...and a beam: where the lens looks, the lantern reaches further and pools on the wall ahead with
                    // a soft but clear edge, so a tunnel has a lit place and dark sides ("murky purple soup", eval16)
                    half cone = smoothstep(0.8h, 0.95h, (half)dot(-ldir, -UNITY_MATRIX_V[2].xyz));
                    // (in shade only: on a sunlit crater floor a pool of lamplight read as the "orange glow" of eval16)
                    half beam = saturate(1.0h - (half)(ld / max(_PipLamp.w * 1.7, 0.1))) * lerp(1.0h, 0.2h, mainLight.shadowAttenuation * cave);
                    half lamp = lndl * (fall * fall * 1.05h + cone * beam * beam * 1.1h);
                    col += albedo * _PipLampCol.rgb * lamp * lerp(0.35h, 1.0h, _RockDetail);
                }

                #if defined(_ADDITIONAL_LIGHTS)
                    InputData inputData = (InputData)0;
                    inputData.positionWS = i.positionWS;
                    inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                    uint count = GetAdditionalLightsCount();
                    #if USE_CLUSTER_LIGHT_LOOP
                    UNITY_LOOP for (uint li = 0; li < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); li++)
                    {
                        Light l = GetAdditionalLight(li, i.positionWS, half4(1,1,1,1));
                        half d = saturate(dot(n, l.direction) * 0.5h + 0.5h) * l.distanceAttenuation * l.shadowAttenuation;
                        col += albedo * l.color * Band(d);
                    }
                    #endif
                    LIGHT_LOOP_BEGIN(count)
                        Light l = GetAdditionalLight(lightIndex, i.positionWS, half4(1,1,1,1));
                        half d = saturate(dot(n, l.direction) * 0.5h + 0.5h) * l.distanceAttenuation * l.shadowAttenuation;
                        col += albedo * l.color * Band(d);
                    LIGHT_LOOP_END
                #endif

                // rim light
                half3 v = normalize(GetWorldSpaceViewDir(i.positionWS));
                half rim = pow(1.0h - saturate(dot(n, v)), _RimPower) * _RimStrength;
                col += _RimColor.rgb * rim * (0.35h + 0.65h * mainLight.shadowAttenuation) * ao;

                // ── loose rock and gems (pass 83) ──
                // dig chips and blast boulders are lit like the rock they came from. The terrain gets a sky fill, the
                // full headlamp and the dig glow; the chips had only the sun and a third of the lamp, so in shade
                // they rendered as near-black polygons beside the tool (eval18 d1_s024, d2_s032, d4_s059).
                if (_Debris > 0.5h)
                {
                    half hemiD = dot(n, (half3)radialUp) * 0.5h + 0.5h;
                    col += albedo * (lerp(half3(0.05h, 0.045h, 0.06h), half3(0.13h, 0.125h, 0.12h), hemiD) + 0.1h);
                    if (_PipLampCol.a > 0.001h)
                    {
                        float3 dl = _PipLamp.xyz - i.positionWS;
                        float dd = length(dl);
                        half dfall = saturate(1.0h - (half)(dd / max(_PipLamp.w, 0.1)));
                        half dndl = saturate(dot(n, (half3)(dl / max(dd, 1e-3))) * 0.85h + 0.15h);
                        col += albedo * _PipLampCol.rgb * dndl * dfall * dfall * 0.7h;
                    }
                    col += Pulses(i.positionWS, 0.0h);
                }
                // gem facets mirror the sun, or Pip's lamp beside the lens, in hard toon glints (flat one-colour
                // crystals read as "blown-out shapes with no facet shading or glints", eval18)
                if (_Crystal > 0.5h)
                {
                    half3 hs = normalize(mainLight.direction + v);
                    half gl = smoothstep(0.955h, 0.98h, dot(n, hs)) * mainLight.shadowAttenuation;
                    half3 glc = mainLight.color * gl;
                    if (_PipLampCol.a > 0.001h)
                    {
                        float3 cl = _PipLamp.xyz - i.positionWS;
                        float cd = length(cl);
                        half3 hl = normalize((half3)(cl / max(cd, 1e-3)) + v);
                        // (narrow: the lamp sits by the lens, so a wide one turned every facet facing you white)
                        half lg = smoothstep(0.978h, 0.993h, dot(n, hl)) * saturate(1.0h - (half)(cd / max(_PipLamp.w * 1.6, 0.1)));
                        glc += _PipLampCol.rgb * lg;
                    }
                    // a glint takes a little of the gem's own colour, and burns brightest toward the glowing tip
                    col += glc * lerp(half3(1.0h, 1.0h, 1.0h), albedo * 1.6h, 0.25h) * (0.7h + i.color.a);
                }

                // emission
                col += _EmissionColor.rgb;
                half em = i.color.a * _VertexEmission;
                if (core > 0.5h)
                {
                    // the core glows on its own, brightest along slow veins, so a broken face reads as hot rock
                    half vein = smoothstep(0.3h, 0.8h, VNoise(i.positionWS * 0.3));
                    em *= lerp(0.7h, 1.6h, vein);
                }
                else if (_OreFlecks > 0.5h)
                {
                    // ore veins: a soft base glow plus twinkling flecks, so an exposed vein reads as
                    // glittering rock instead of one flat glowing slab
                    // each 45 cm cell may hold one round glint (a little sphere round a jittered point, cut by the
                    // surface), so flecks are sparkles, never the cell's own square
                    float3 q = i.positionWS * 2.2;
                    float3 cell = floor(q);
                    half hsh = frac(sin(dot(cell, float3(12.9898, 78.233, 37.719))) * 43758.5453);
                    float3 jit = frac(float3(hsh * 13.7, hsh * 71.3, hsh * 37.1)) * 0.5 + 0.25;
                    half glint = 1.0h - smoothstep(0.1h, 0.22h, (half)length(frac(q) - jit));
                    half fleck = step(0.6h, hsh) * glint;
                    half tw = 0.55h + 0.45h * sin(_Time.y * 2.6 + hsh * 40.0);
                    // far away the glints shrink below a pixel: melt them into a soft average glow
                    float od = distance(_WorldSpaceCameraPos, i.positionWS);
                    half far = saturate((od - 25.0) / 60.0);
                    // (and from orbit the glow goes out with the vein colour, or each cell is a pale blotch, eval16)
                    em *= lerp(0.42h + fleck * tw * 2.4h, 0.5h, far) * lerp(1.0h, 0.25h, saturate((od - 60.0) / 40.0));
                }
                col += albedo * em;
                col += digEmit;
                // (rock and crystals only: a ring of light washing over Pip reads as a glitch)
                half oreMask = saturate(i.color.a * 4.0h);
                col += Pulses(i.positionWS, oreMask) * saturate(_RockDetail + oreMask);

                // clean, softly lit rim where the tunnel cut-away opens the rock
                col = lerp(col, col * 0.6h + half3(0.95h, 0.75h, 0.5h) * 0.35h, cutRim * 0.7h);

                col = MixFog(col, i.fog);
                col = ApplyDepthFog(col, i.positionWS);
                // glass: clear where you look straight through, bright at the edges of the bubble
                half edge = pow(1.0h - saturate(dot(n, v)), 2.2h) * _FresnelAlpha;
                return half4(col, saturate(_Alpha * _BaseColor.a + edge) * _Fade);
            }
            ENDHLSL
        }

        // Ink outline (inverted hull): back faces pushed out along the normal by a constant number of pixels, thinning
        // with distance, in a dark shade of the base colour. Off (zero-area) unless _OutlineWidth > 0, which Mats sets
        // for opaque, non-glowing props and characters.
        Pass
        {
            Name "Outline"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Front
            ZWrite On
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex OVert
            #pragma fragment OFrag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            struct A { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 uv2 : TEXCOORD2; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; half fog : TEXCOORD1; UNITY_VERTEX_INPUT_INSTANCE_ID };
            V OVert (A v)
            {
                V o = (V)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                if (_OutlineWidth <= 0.01h || _Fade < 0.999h) { o.positionCS = float4(0, 0, 0, 1); return o; }
                float3 posWS = NearShrinkWS(TransformObjectToWorld(v.positionOS.xyz), v.uv2);
                float3 nWS = TransformObjectToWorldNormal(v.normalOS);
                float4 cs = TransformWorldToHClip(posWS);
                float2 ncs = mul((float3x3)UNITY_MATRIX_VP, nWS).xy;
                float len = length(ncs);
                float2 dir = len > 1e-5 ? ncs / len : float2(0, 0);
                float dist = distance(posWS, _WorldSpaceCameraPos);
                float px = _OutlineWidth * saturate(16.0 / max(dist, 0.5));
                cs.xy += dir * px * 2.0 / _ScreenParams.xy * cs.w;
                o.positionCS = cs;
                o.positionWS = posWS;
                o.fog = ComputeFogFactor(cs.z);
                return o;
            }
            half4 OFrag (V i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                CutawayClip(i.positionWS, i.positionCS);
                half3 col = _BaseColor.rgb * half3(0.24h, 0.2h, 0.28h);
                col = MixFog(col, i.fog);
                col = ApplyDepthFog(col, i.positionWS);
                return half4(col, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct A { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 uv2 : TEXCOORD2; };
            struct V { float4 positionCS : SV_POSITION; };

            V ShadowVert (A v)
            {
                V o;
                float3 posWS = NearShrinkWS(TransformObjectToWorld(v.positionOS.xyz), v.uv2);
                float3 nWS = TransformObjectToWorldNormal(v.normalOS);
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDir = normalize(_LightPosition - posWS);
                #else
                    float3 lightDir = _LightDirection;
                #endif
                float4 cs = TransformWorldToHClip(ApplyShadowBias(posWS, nWS, lightDir));
                #if UNITY_REVERSED_Z
                    cs.z = min(cs.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    cs.z = max(cs.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                o.positionCS = cs;
                return o;
            }
            half4 ShadowFrag (V i) : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On
            ColorMask R
            Cull [_Cull]
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DVert
            #pragma fragment DFrag
            struct A { float4 positionOS : POSITION; float4 uv2 : TEXCOORD2; };
            struct V { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; };
            V DVert (A v) { V o; o.positionWS = NearShrinkWS(TransformObjectToWorld(v.positionOS.xyz), v.uv2); o.positionCS = TransformWorldToHClip(o.positionWS); return o; }
            half DFrag (V i) : SV_Target { CutawayClip(i.positionWS, i.positionCS); return i.positionCS.z; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormals" }
            ZWrite On
            Cull [_Cull]
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex NVert
            #pragma fragment NFrag
            struct A { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 uv2 : TEXCOORD2; };
            struct V { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; float3 positionWS : TEXCOORD1; };
            V NVert (A v) { V o; o.positionWS = NearShrinkWS(TransformObjectToWorld(v.positionOS.xyz), v.uv2); o.positionCS = TransformWorldToHClip(o.positionWS); o.normalWS = TransformObjectToWorldNormal(v.normalOS); return o; }
            half4 NFrag (V i) : SV_Target { CutawayClip(i.positionWS, i.positionCS); return half4(NormalizeNormalPerPixel(i.normalWS), 0); }
            ENDHLSL
        }
    }
    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
