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
        _HeroRim ("Hero rim: a full-strength cool rim in shade and in the deep (Pip)", Float) = 0
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src Blend", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst Blend", Float) = 0
        [Enum(Off,0,On,1)] _ZWrite ("ZWrite", Float) = 1
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
        // the Outline pass's render state: an ink hull for props; on the terrain, the section cap's stencil count (pass 100)
        [Enum(UnityEngine.Rendering.CullMode)] _OutlineCull ("Outline pass: Cull", Float) = 1
        [Enum(Off,0,On,1)] _OutlineZWrite ("Outline pass: ZWrite", Float) = 1
        [Enum(UnityEngine.Rendering.CompareFunction)] _OutlineZTest ("Outline pass: ZTest", Float) = 4
        _OutlineColorMask ("Outline pass: ColorMask", Float) = 15
        _CutStencilWrite ("Outline pass: stencil write mask (terrain: 1)", Float) = 0
        [Enum(UnityEngine.Rendering.StencilOp)] _CutStencilPass ("Outline pass: stencil op (terrain: Invert)", Float) = 0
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
            half _HeroRim;
        CBUFFER_END

        // Tunnel cut-away (set by ThirdPersonCamera): terrain between the camera and Pip is dissolved
        // so the camera can stay back in narrow tunnels. _CutCam.xyz = camera, .w = on (0..1 blend);
        // _CutPip.xyz = the pivot over Pip, .w = how far from the camera (along the line to the pivot) the cut lies.
        float4 _CutCam;
        float4 _CutPip;
        #include "CutCap.hlsl"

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
            // ...and those on the rock a tunnel cut-away took away go with it (pass 100, CutCap.hlsl)
            if (_Cutaway > 0.5h) k = min(k, CutShrinkK(aWS, rad));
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
        // scorch marks (FX.ImpactMark, pass 101): xyz centre, w radius; N.xyz ground normal, N.w seed; S = strengths
        float4 _Impact[4];
        float4 _ImpactN[4];
        half4 _ImpactS;
        float4 _ImpactBound;
        half _ImpactOn;

        half Ring(float3 p, float4 pulse, half width, half trail, half trailWeight)
        {
            float d = distance(p, pulse.xyz);
            half front = 1.0h - smoothstep(0.0h, width, (half)abs(d - pulse.w));
            half behind = (half)step(d, pulse.w) * (1.0h - smoothstep(0.0h, trail, (half)(pulse.w - d)));
            return front + behind * trailWeight;
        }

        // ── the scan wave (pass 101) ──
        // A sonar sweep drawn on the ground itself, so it hugs every bump and wall it crosses: a crisp white-cyan front
        // with an ink line just ahead of it, three ripples chasing it, and a cyan wash over the ground it has swept
        // (eval20: "the scan ring is a loop of the same puffs", 06_scan). Ore it crosses flares.
        half ScanWave(float3 p)
        {
            float x = _Pulse0.w - distance(p, _Pulse0.xyz);      // metres behind the front (negative: ahead of it)
            if (x < -0.3 || x > 7.0) return 0.0h;
            half hx = (half)x;
            half front = smoothstep(-0.05h, 0.03h, hx) * (1.0h - smoothstep(0.4h, 0.5h, hx));
            half hot = smoothstep(-0.05h, 0.03h, hx) * (1.0h - smoothstep(0.1h, 0.16h, hx));
            half rip = 0.0h;
            UNITY_UNROLL for (int k = 1; k <= 3; k++)
            {
                half c = (half)k * 1.5h;
                rip += (1.0h - smoothstep(0.07h, 0.13h, abs(hx - c))) * (0.62h - 0.15h * (half)k);
            }
            half wash = (1.0h - smoothstep(0.0h, 6.5h, hx)) * step(0.0h, hx) * 0.16h;
            return front * 1.5h + hot * 1.2h + rip + wash;
        }

        /// The ink line running just ahead of the scan front and the cyan the wave lays on the rock (a multiplier on
        /// the lit colour).
        half3 ScanInk(float3 p)
        {
            if (_PulseCol0.a <= 0.001h) return half3(1.0h, 1.0h, 1.0h);
            half x = (half)(_Pulse0.w - distance(p, _Pulse0.xyz));
            half inkLine = smoothstep(-0.3h, -0.22h, x) * (1.0h - smoothstep(-0.07h, -0.02h, x));
            half a = saturate(_PulseCol0.a * 1.6h);
            // the rock under the wave takes its colour before the glow is added, so on pale rock the wave reads
            // cyan and not as a white smear (smoke_t2/06)
            half w = saturate(ScanWave(p) * 0.55h) * a;
            half3 tint = lerp(half3(1.0h, 1.0h, 1.0h), half3(0.42h, 0.9h, 1.0h), w);
            return tint * (1.0h - inkLine * 0.55h * a);
        }

        half3 Pulses(float3 p, half oreMask)
        {
            half3 e = 0;
            // ore lights up as the scan passes over it
            if (_PulseCol0.a > 0.001h)
            {
                half w = ScanWave(p);
                // (white-hot at the front, cyan behind it)
                half3 sc = lerp(_PulseCol0.rgb, half3(0.85h, 1.0h, 0.98h), saturate(w - 1.4h));
                e += sc * _PulseCol0.a * w * (1.0h + oreMask * 7.0h);
            }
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

        // ── scorch marks (FX.ImpactMark, pass 101) ──
        // A blast, a shell or a pebble leaves a sooty disc with a wobbly crisp edge and a few jagged cracks running out
        // of it for a few seconds (eval20: "impact flashes and decals"). Big impacts only, never a dig: noise cracks
        // under every bite netted the ground in dark veins (pass 83). Pixels outside the marks' bound skip it.
        half3 ImpactMarks(float3 pw, half3 albedo)
        {
            if (_ImpactOn <= 0.001h) return albedo;
            float3 bd = pw - _ImpactBound.xyz;
            if (dot(bd, bd) > _ImpactBound.w * _ImpactBound.w) return albedo;
            half dark = 0.0h;
            UNITY_UNROLL for (int k = 0; k < 4; k++)
            {
                half st = _ImpactS[k];
                float4 c = _Impact[k];
                if (st <= 0.001h || c.w <= 0.0) continue;
                float3 nn = _ImpactN[k].xyz;
                float seed = _ImpactN[k].w;
                float3 v = pw - c.xyz;
                float r = length(v) / c.w;
                if (r > 1.9) continue;
                float3 t1 = normalize(cross(nn, abs(nn.y) < 0.9 ? float3(0, 1, 0) : float3(1, 0, 0)));
                float3 t2 = cross(nn, t1);
                float ang = atan2(dot(v, t2), dot(v, t1));
                // the soot: a disc whose rim wobbles, cut crisp, a shade darker toward its heart
                half wob = (half)(0.9 + 0.09 * sin(ang * 5.0 + seed * 7.0) + 0.05 * sin(ang * 11.0 + seed * 3.0));
                half hr = (half)r;
                half disc = 1.0h - smoothstep(wob - 0.035h, wob + 0.035h, hr);
                half soot = disc * lerp(0.62h, 0.4h, saturate(hr / wob));
                // cracks: jagged lines out of the rim, some sectors left whole, thinning to a point
                float sec = ang * (7.0 / 6.2831853) + seed * 5.0 + 0.16 * sin(r * 9.0 + seed * 11.0);
                float cell = floor(sec);
                half keep = step(0.35h, (half)frac(sin(cell * 12.9898 + seed * 78.233) * 43758.5453));
                half f = (half)abs(frac(sec) - 0.5) * 2.0h;          // 0 on the crack's centre line
                half wdt = 0.16h * saturate((1.75h - hr) / 1.0h);
                half crack = (1.0h - smoothstep(wdt * 0.6h, wdt, f)) * step(0.7h, hr) * keep;
                dark = max(dark, max(soot, crack * 0.7h) * st);
            }
            return albedo * (1.0h - dark);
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
            // A section, not a porthole (pass 92): all the terrain between the lens and a plane square to the sightline
            // goes, across the whole frame, and the picture is what lies past the plane: Pip's own tunnel and the rock
            // round it, drawn from inside as lit rock. A cone round the sightline, wide at the lens and 0.75 m at Pip,
            // left a ring through a wall behind a huge blurred foreground (eval19 d5_s083: "a circular cutaway"). The
            // plane passes through the floor just behind Pip's heels (the camera works it out: _CutPip.w, metres from
            // the lens), and sweeps out from the lens as the cut opens.
            float3 a = _CutCam.xyz;
            float3 ab = _CutPip.xyz - a;
            float L = length(ab);
            float3 ax = ab / max(L, 1e-4);
            float t = dot(posWS - a, ax);                            // metres along the lens-to-Pip line
            float tc = _CutPip.w * saturate(_CutCam.w * 1.25);
            clip(t - tc);
            // a thin dark line (a couple of pixels) where the section meets a surface, so the cut reads as cut
            // (pass 100: an ink line, about three pixels, round the cap: "a cleanly outlined section cap")
            float w = max(fwidth(t) * (CutCapLive() ? 2.8 : 1.5), 0.004);
            return (half)(1.0 - saturate((t - tc) / w));
        }

        // The terrain's Outline pass is the section cap's stencil count while a cut is open (pass 100, CutCap.hlsl): the
        // voxel terrain only (not the gem clusters and stones that copy its material), and only for the lens that cuts.
        bool CutParityPass()
        {
            return _Cutaway > 0.5h && _RockDetail > 0.5h && _NearShrink < 0.5h && _OutlineWidth <= 0.01h
                && CutCapLive() && distance(_WorldSpaceCameraPos, _CutCam.xyz) < 0.05;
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
            #include "DeepLight.hlsl"
            #define CUTCAP_LOOK
            #include "CutCap.hlsl"

            // ── the sun's shadow (pass 89) ──
            // _SDShadowDebug (diagnostics, Testing/ShotLab): 1 tints the sunlight by cascade (red, green, blue, yellow;
            // magenta past the last one), 2 draws the sun's shadows and bands as pass 88 did
            float _SDShadowDebug;

            // the sun's shadow read from one cascade's tile of the atlas
            half SunShadowFrom(float3 positionWS, int c)
            {
                return MainLightRealtimeShadow(float4(mul(_MainLightWorldToShadow[c], float4(positionWS, 1.0)).xyz, 0.0));
            }

            // URP reads each pixel's shadow from one cascade, with no blend. Where the cascades disagree (each has its
            // own texel size, bias and filter width, so a lip or a crack shadows differently) the switch is a hard
            // line across the rock. Over the outer quarter of each cascade's sphere, fade into the next one, so a
            // switch is a gentle ramp instead.
            // Past the last sphere there is no shadow at all, and URP stopped it dead there: on its outer stretch
            // the shadow fades out instead. (Not URP's fade by distance from the lens: that ends at the shadow
            // distance, inside the last sphere, and wiped the real shadows off the far half of a long shot.)
            half SunShadowBlend(float3 positionWS, half atten)
            {
                #if defined(_MAIN_LIGHT_SHADOWS_CASCADE) && defined(MAIN_LIGHT_CALCULATE_SHADOWS)
                    half ci = ComputeCascadeIndex(positionWS);
                    UNITY_BRANCH if (ci > 3.5h) return atten;
                    UNITY_BRANCH if (ci > 2.5h)
                    {
                        float3 dl = positionWS - _CascadeShadowSplitSpheres3.xyz;
                        half kl = (half)sqrt(dot(dl, dl) / max(_CascadeShadowSplitSphereRadii.w, 1e-4));
                        return lerp(atten, 1.0h, smoothstep(0.85h, 1.0h, kl));
                    }
                    int c = (int)ci;
                    float3 here = c == 0 ? _CascadeShadowSplitSpheres0.xyz : c == 1 ? _CascadeShadowSplitSpheres1.xyz : _CascadeShadowSplitSpheres2.xyz;
                    float3 next = c == 0 ? _CascadeShadowSplitSpheres1.xyz : c == 1 ? _CascadeShadowSplitSpheres2.xyz : _CascadeShadowSplitSpheres3.xyz;
                    float r2 = c == 0 ? _CascadeShadowSplitSphereRadii.x : c == 1 ? _CascadeShadowSplitSphereRadii.y : _CascadeShadowSplitSphereRadii.z;
                    float r2n = c == 0 ? _CascadeShadowSplitSphereRadii.y : c == 1 ? _CascadeShadowSplitSphereRadii.z : _CascadeShadowSplitSphereRadii.w;
                    float3 d = positionWS - here, dn = positionWS - next;
                    half k = (half)sqrt(dot(d, d) / max(r2, 1e-4));    // 0 at the sphere's centre, 1 on its edge
                    // (only where the next cascade's sphere holds the point too: near the lens it may not)
                    UNITY_BRANCH if (k < 0.75h || dot(dn, dn) >= r2n) return atten;
                    return lerp(atten, SunShadowFrom(positionWS, c + 1), smoothstep(0.75h, 1.0h, k));
                #else
                    return atten;
                #endif
            }

            Light SunLight(float3 positionWS, half3 n)
            {
                float4 shadowCoord = TransformWorldToShadowCoord(positionWS);
                Light light = GetMainLight(shadowCoord);
                // cascades blend into each other, and the shadow fades out before the last cascade's edge
                if (_SDShadowDebug < 1.5) light.shadowAttenuation = SunShadowBlend(positionWS, light.shadowAttenuation);
                if (_SDShadowDebug > 0.5 && _SDShadowDebug < 1.5)
                {
                    half ci = ComputeCascadeIndex(positionWS);
                    half3 tint = ci < 0.5h ? half3(1.0h, 0.25h, 0.25h) : ci < 1.5h ? half3(0.25h, 1.0h, 0.25h)
                               : ci < 2.5h ? half3(0.3h, 0.5h, 1.0h) : ci < 3.5h ? half3(1.0h, 1.0h, 0.25h) : half3(1.0h, 0.2h, 1.0h);
                    light.color = tint * 2.0h;
                }
                return light;
            }

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                half4  color      : COLOR;
                float2 uv         : TEXCOORD0;
                float2 uv1        : TEXCOORD1;   // terrain: wear (0 weathered .. 1 just dug), cavity (−1 ridge .. +1 hollow)
                float4 uv2        : TEXCOORD2;   // near-shrink anchor (object space) + radius; terrain: ore colour × weight, weight
                float4 uv3        : TEXCOORD3;   // terrain: province a, b, convexity (1/m), depth under the first surface (m); gems: edge distances
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                half4  color      : TEXCOORD2;
                half   fog        : TEXCOORD3;
                float4 aoMat      : TEXCOORD4;   // terrain: baked occlusion, material id; zw = wear, cavity (UV1)
                float4 ore        : TEXCOORD5;   // terrain: ore colour (linear) × weight, weight
                float4 fld        : TEXCOORD6;   // terrain: province a, b, convexity, depth; gems: facet edge distances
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
                    o.aoMat = float4(_BakedAO > 0.5h ? v.uv : float2(1, 0), v.uv1);
                    // the voxel terrain carries its ore, province and depth fields in UV2/UV3 (loose stones use UV2
                    // for their shrink anchor instead)
                    bool fieldsOn = _RockDetail > 0.5h && _NearShrink < 0.5h;
                    o.ore = fieldsOn ? v.uv2 : float4(0, 0, 0, 0);
                    // (gem clusters carry their facets' edge distances there instead: CrystalRims)
                    o.fld = (fieldsOn || _Crystal > 0.5h) ? v.uv3 : float4(0, 0, 0, 0);
                #else
                    o.color = half4(1,1,1,0);
                    o.aoMat = float4(1, 0, 1, 1);
                    o.ore = 0;
                    o.fld = 0;
                #endif
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            // ═══ Rock and ore that read (pass 91) ═══
            // eval19: "large blotchy vertex-colour zones ignore the form, triangle faceting shows everywhere ... ore
            // veins are flat-painted slabs or paper-cutout polygons, and the pad pillar is a flat yellow/purple stripe";
            // "the hole itself is a soft-edged dent"; "add depth strata every ~5 m with their own rock colour".

            float3 Hash33(float3 p)
            {
                p = frac(p * float3(0.1031, 0.1030, 0.0973));
                p += dot(p, p.yxz + 33.33);
                return frac((p.xxy + p.yxx) * p.zyx);
            }

            // The rock under the weathered skin, by depth under the Grumble's first surface: a new rock about every
            // 5 m, each its own colour (linear), so a dig shows how deep it goes and day 5 doesn't look like day 1.
            // They replace the rock's hue (the old bands tinted a violet rock, and stayed violet). Crisp edges.
            half3 RockBandColor(float dd, float ddFw)
            {
                half3 c = half3(0.45h, 0.25h, 0.18h);                                                          // 0-5 m: terracotta subsoil
                c = lerp(c, half3(0.19h, 0.23h, 0.38h), (half)smoothstep(5.0 - ddFw, 5.0 + ddFw, dd));       // 5-10: slate blue
                c = lerp(c, half3(0.11h, 0.30h, 0.26h), (half)smoothstep(10.0 - ddFw, 10.0 + ddFw, dd));     // 10-15: verdigris
                c = lerp(c, half3(0.28h, 0.11h, 0.28h), (half)smoothstep(15.0 - ddFw, 15.0 + ddFw, dd));     // 15-20: plum
                c = lerp(c, half3(0.32h, 0.07h, 0.08h), (half)smoothstep(20.0 - ddFw, 20.0 + ddFw, dd));     // 20-25: oxblood
                c = lerp(c, half3(0.42h, 0.15h, 0.05h), (half)smoothstep(25.0 - ddFw, 25.0 + ddFw, dd));     // 25-30: rust
                c = lerp(c, half3(0.13h, 0.06h, 0.055h), (half)smoothstep(30.0 - ddFw, 30.0 + ddFw, dd));    // 30 m on: ember basalt
                return c;
            }

            // The rim of a dug hole, cut per pixel from the wear field (1 inside a fresh cut, falling to 0 about 1.6 m
            // out): fresh = the cut, lip = a pale band of broken crust just outside it, inner = a dark line just inside.
            // (The wear used to be painted into the corners and blended over the facets: a soft-edged dent.)
            void RockWear(float wear, float wFw, out half fresh, out half lip, out half inner)
            {
                fresh = (half)smoothstep(0.6 - wFw, 0.6 + wFw, wear);
                lip = (half)smoothstep(0.43 - wFw, 0.43 + wFw, wear) * (1.0h - fresh);
                inner = fresh * (1.0h - (half)smoothstep(0.67 - wFw, 0.67 + wFw, wear + wFw * 0.5));
            }

            // A vein is rock studded with cut gems, not a flat fill: 3-D cells about 45 cm across; where a slow noise
            // clusters them, a cell holds a gem whose outline is the cell's own, shrunk (angular), split into facets that
            // take the light differently, sunk in a dark socket, with a thin glowing rim. aa = a pixel's size in metres
            // here (no derivatives: this runs inside a branch). Returns the gem's cover.
            half OreGems(float3 p, half density, float aa, out half facet, out half rim, out half socket)
            {
                const float S = 2.3;                       // cells per metre
                float3 q = p * S;
                float3 cell = floor(q);
                float3 f = q - cell;
                float d1 = 9.0, d2 = 9.0;
                float3 id1 = 0, r1 = 0;
                UNITY_UNROLL for (int z = -1; z <= 1; z++)
                UNITY_UNROLL for (int y = -1; y <= 1; y++)
                UNITY_UNROLL for (int x = -1; x <= 1; x++)
                {
                    float3 o = float3(x, y, z);
                    float3 r = o + Hash33(cell + o) * 0.8 + 0.1 - f;
                    float d = dot(r, r);
                    if (d < d1) { d2 = d1; d1 = d; id1 = cell + o; r1 = r; }
                    else if (d < d2) d2 = d;
                }
                float edge = (sqrt(d2) - sqrt(d1)) * 0.5 / S;  // ≈ metres to the cell's border
                float3 h = Hash33(id1 + 17.31);
                // clusters: a slow noise over the vein gathers the gems into knots with bare rock between
                half cl = (half)VNoise(id1 * 0.37 + 4.2);
                half has = step(h.x, density * (0.25h + 1.05h * cl));
                float gap = lerp(0.07, 0.13, h.z);
                half cover = (half)smoothstep(gap - aa, gap + aa, edge) * has;
                // facets: the gem's face split through its heart along two random cuts, plus a flat table in the middle
                float3 a1 = normalize(h - 0.5 + float3(0.01, 0, 0));
                float3 a2 = normalize(cross(a1, float3(0.3, 0.9, 0.2)));
                half s1 = (half)step(0.0, dot(r1, a1)), s2 = (half)step(0.0, dot(r1, a2));
                half table = 1.0h - (half)smoothstep(0.13 - aa * S, 0.13 + aa * S, sqrt(d1));
                facet = lerp(lerp(0.6h, 0.95h, s1), lerp(1.2h, 0.8h, s1), s2) * lerp(0.9h, 1.1h, (half)h.y);
                facet = lerp(facet, 1.35h, table);
                rim = (half)(1.0 - smoothstep(gap + aa, gap + 0.016 + aa * 1.5, edge)) * cover;
                socket = (half)smoothstep(gap - 0.035 - aa, gap - 0.035 + aa, edge) * (1.0h - cover) * has;
                return cover;
            }

            // The landing pad is built, not grown: riveted deck plates on top; just under the deck's rounded lip, a
            // narrow hazard band; below it and under any overhang, bolted steel plates. (Diagonal stripes down the
            // whole side read as "a flat yellow/purple stripe", eval19 d5_s080.) up = how far the face looks up off the
            // rock (0 for a wall or anything looking down).
            half3 PadPlinth(half3 albedo, float3 pw, half up, float depth, float camD, half orbit)
            {
                half3 g = (half3)abs(frac(pw / 1.35) - 0.5);
                half seam = smoothstep(0.455h, 0.49h, max(g.x, max(g.y, g.z))) * (1.0h - smoothstep(25.0h, 55.0h, (half)camD));
                half3 deck = albedo * (1.0h - seam * 0.35h);
                half deckK = smoothstep(0.68h, 0.74h, up);
                // the band rides the lip, where the face looks half up and half out. (By depth, a raised pad's whole
                // side read depth ~0 and striped, bot_s3 d4_s062; by |up|, a dug, undercut side's overhangs striped too,
                // bot_s5 d5_s066: only faces that look up get it.)
                half hz = smoothstep(0.4h, 0.46h, up) * (1.0h - deckK);
                half stripe = step(0.5h, frac((pw.x + pw.y + pw.z) * 1.15));
                half3 hazard = lerp(half3(0.035h, 0.03h, 0.04h), half3(0.86h, 0.52h, 0.07h), stripe);
                float3 pq = pw / 0.9;
                half3 pg = (half3)abs(frac(pq) - 0.5);
                half pseam = smoothstep(0.43h, 0.475h, max(pg.x, max(pg.y, pg.z))) * (1.0h - smoothstep(20.0h, 45.0h, (half)camD));
                half tone = 0.86h + 0.24h * (half)Hash31(floor(pq) + 3.7);
                half3 steel = half3(0.17h, 0.18h, 0.23h) * tone * (1.0h - pseam * 0.55h);
                steel *= lerp(1.0h, 0.6h, (half)smoothstep(1.0, 2.8, depth));
                // a dark gap between the stripes and the plates, so the band reads as a painted strip on the edge
                steel *= lerp(1.0h, 0.45h, smoothstep(0.32h, 0.37h, up) * (1.0h - hz));
                half3 sideCol = lerp(steel, hazard, hz);
                // from the hub the sides settle to one dark grey (a stripe there is a few pixels of noise)
                sideCol = lerp(sideCol, half3(0.12h, 0.12h, 0.15h), orbit);
                return lerp(sideCol, deck, deckK);
            }

            // ═══ Rock with grain (pass 98) ═══
            // eval20: "Rock has almost no material read. The surface is smooth pastel lumps with smeared, blurry colour
            // blotches, and freshly dug walls are flat untextured brown planes shaded with soft dark smudges rather than
            // shaped occlusion." Stone has a grain you can see at dig distance: a painted tile (tools/art/rock_grain.py)
            // of big angular plates, patches of small chips each tilted its own way, cracks, worn edges and grit, read
            // triplanar in world space at two scales. The chips bend the lighting normal, so the sun picks them out and a
            // cel band's edge runs ragged along them; the soft fields (hollows, crevices, a cut's rim) are cut into crisp
            // steps whose edges follow the same chips.
            TEXTURE2D(_RockGrainTex); SAMPLER(sampler_RockGrainTex);
            float4 _RockGrain;      // (RockGrain.cs) x = on (0: the rock as before pass 98), y = fine tile (m), z = coarse tile (m)

            // one triplanar read: the three projections weighted by w; the slope comes back as a world-space offset
            // to take off the normal (tile channels: slope u, slope v, curvature, tone). Explicit gradients (dx, dy:
            // the position's screen derivatives), as it's read inside a branch.
            half4 GrainTri(float3 p, float3 dx, float3 dy, half3 w, float tile, float2 shift, out half3 slope)
            {
                float it = 1.0 / tile;
                float3 q = p * it; dx *= it; dy *= it;
                half4 tx = SAMPLE_TEXTURE2D_GRAD(_RockGrainTex, sampler_RockGrainTex, q.zy + shift, dx.zy, dy.zy);
                half4 ty = SAMPLE_TEXTURE2D_GRAD(_RockGrainTex, sampler_RockGrainTex, q.xz + shift.yx, dx.xz, dy.xz);
                half4 tz = SAMPLE_TEXTURE2D_GRAD(_RockGrainTex, sampler_RockGrainTex, q.xy - shift, dx.xy, dy.xy);
                half2 sx = tx.rg * 2.0h - 1.0h, sy = ty.rg * 2.0h - 1.0h, sz = tz.rg * 2.0h - 1.0h;
                slope = w.x * half3(0.0h, sx.y, sx.x) + w.y * half3(sy.x, 0.0h, sy.y) + w.z * half3(sz.x, sz.y, 0.0h);
                return tx * w.x + ty * w.y + tz * w.z;
            }

            // The grain at p, seen from camD: slope (to bend the normal by), tone and curvature (each about −0.5..0.5;
            // curvature < 0 a crack or seam, > 0 a worn edge). The fine tile's chips fade out by 30 m; the coarse
            // tile's plates (a couple of metres) carry on to 65 m, so a mound across the crater isn't a smooth blob.
            // A steep blend between the projections, so two of them never ghost into a blur.
            void RockGrainAt(float3 p, float3 dx, float3 dy, half3 n, float camD, out half3 slope, out half tone, out half curv)
            {
                half3 w = abs(n); w *= w; w *= w; w *= w;
                w /= w.x + w.y + w.z;
                half3 sF, sC;
                half4 f = GrainTri(p, dx, dy, w, _RockGrain.y, float2(0.0, 0.0), sF);
                half4 c = GrainTri(p, dx, dy, w, _RockGrain.z, float2(0.37, 0.61), sC);
                half kF = 1.0h - (half)smoothstep(12.0, 30.0, camD);
                half kC = 1.0h - (half)smoothstep(30.0, 65.0, camD);
                // (the coarse tile's cracks are 4 cm lines: from 20 m on they drew a crazed web over every mound, so
                // it gives mostly its plates' tone and tilt)
                slope = sF * kF + sC * (kC * 0.5h);
                tone = (f.a - 0.5h) * kF + (c.a - 0.5h) * (kC * 0.55h);
                curv = (f.b - 0.5h) * kF + (c.b - 0.5h) * (kC * 0.2h);
            }

            // the grain painted on: each plate and chip its own shade, grit flecks, cracks and pits dark, worn edges
            // catching the light. Broken rock (a cut, a tunnel wall) shows it at full strength; the old weathered crust
            // is worn smoother, so a cut stands out from the ground round it
            half3 GrainAlbedo(half3 albedo, half tone, half curv, half cut)
            {
                half crack = saturate(-curv * 2.4h);
                half edge = saturate(curv * 2.6h);
                // (gentle: at 0.55-0.7 the cracks drew a crazed web that buried the strata in a shaft, bot d2_s042)
                albedo *= (1.0h + tone * lerp(1.1h, 1.5h, cut)) * (1.0h - crack * lerp(0.28h, 0.42h, cut));
                return albedo + albedo * edge * lerp(0.1h, 0.28h, cut) + edge * half3(0.015h, 0.013h, 0.01h) * cut;
            }

            // Each chip takes the sun on its own: how much its tilt turns it toward or away from the sun, in three crisp
            // steps (−1, 0, 1). The bands alone change only where a chip crosses a band's edge.
            half GrainFacet(half3 n, half3 nL, half3 l)
            {
                half d = dot(nL - n, l);
                return smoothstep(0.05h, 0.08h, d) - (1.0h - smoothstep(-0.08h, -0.05h, d));
            }

            // Gem clusters (OreCrystals): every real facet edge glows (UV3 carries the corners' distances to the real
            // edges; a quad's diagonal and the buried root never get a 0). Brightest toward the tip.
            half3 CrystalRims(float4 bc, half3 albedo, half glow)
            {
                float e = min(bc.x, min(bc.y, bc.z));
                float w = max(fwidth(e) * 1.3, 0.05);
                half rim = 1.0h - (half)smoothstep(w * 0.35, w, e);
                rim *= (half)step(0.5, bc.x + bc.y + bc.z);     // (a mesh without the edge distances never glows)
                return (albedo * 1.5h + 0.06h) * rim * (0.35h + glow * 1.2h);
            }
            // far away a facet is a few pixels wide and the hard bands flip from triangle to triangle, which
            // read as photo noise on the distant Grumble: the band edge softens with distance (set in frag)
            static half gBandSoft;
            // underground the sky's violet shade fades to a neutral one (set in frag), so the rock's own banded
            // colours show in a tunnel instead of one purple haze (eval18 d1_s025, d2_s032)
            static half gShadeNeutral;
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
                half3 shadowCol = albedo * lerp((half3)Luminance(_ShadowTint.rgb), _ShadowTint.rgb, 0.55h * (1.0h - gShadeNeutral));
                return lerp(shadowCol, albedo, lit) * light.color;
            }

            half4 frag (Varyings i, FRONT_FACE_TYPE isFront : FRONT_FACE_SEMANTIC) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                half cutRim = CutawayClip(i.positionWS, i.positionCS);
                // terrain seen from inside (the camera drops culling while it cuts a window or sits near a wall):
                // the far side of the shell is drawn as a solid cross-section of rock, so the stars never show
                // through the walls of a cut-away and a lens in a wall sees rock, not the sky behind it
                half capK = 0.0h;
                if (_Cutaway > 0.5h && !IS_FRONT_VFACE(isFront, true, false))
                {
                    // the finale's molten core: veined and uneven, hottest in the seams (a flat orange read as
                    // "large flat, unlit orange planes")
                    if (_CapGlow.a > 0.001h)
                    {
                        half grain = 0.8h + 0.32h * (half)VNoise(i.positionWS * 0.9) + 0.1h * (half)VNoise(i.positionWS * 3.1);
                        half3 rockc = _BaseColor.rgb * i.color.rgb * 0.46h * grain;
                        half3 capc = lerp(rockc, rockc * 1.7h + half3(0.1h, 0.07h, 0.04h), cutRim);
                        half vein = VNoise(i.positionWS * 0.35);
                        half hot = smoothstep(0.35h, 0.75h, vein) * 0.8h + 0.2h * VNoise(i.positionWS * 1.3);
                        capc += _CapGlow.rgb * lerp(0.25h, 1.4h, hot) + half3(0.25h, 0.18h, 0.08h) * hot * hot;
                        return half4(ApplyDepthFog(capc, i.positionWS), 1);
                    }
                    // Pass 100: in a cut, rock on the plane is a flat cut face of stone (CutCap.hlsl). The cap quad paints it
                    // at the plane's depth over this; here, cheaply, the stone's band in shadow (none of the far crust's
                    // shading runs, once per hidden back face).
                    if (CutCapLive()) return CutBackFace(i.positionWS, cutRim);
                    // (seen from inside without a cut, the landing pad's plinth is plain rock, not a grid of steel plates:
                    // eval20 d4_s067's "stray dark grid mesh" was the pad's plates seen from below)
                    if (abs(i.aoMat.y - 6.0) < 0.5) i.aoMat.y = 2.0;
                    // In play the section is the rock itself: turned to face the lens, it runs through the same lit,
                    // grained, layered shading as any wall below, a shade darker so it still reads as cut. (Its own flat
                    // colour at 46% filled half of eval18's d3_s050 with "huge flat blue untextured planes".)
                    i.normalWS = -i.normalWS;
                    // ...and plain rock, without the surface's ore paint: since pass 92 the cut opens the whole frame,
                    // and the inside of a hill's crust kept its veins, a blotchy painted bowl (pass 92's bot, d2_s033)
                    i.ore = 0;
                    capK = 1.0h;
                }
                half far = saturate((distance(i.positionWS, _WorldSpaceCameraPos) - 30.0) / 70.0);
                // (0.42 smeared the far terminator into watercolour, eval16 "smeary"; 0.3 still read as soft dough on
                // the hub's Grumble, eval18, where its facets are a dozen pixels wide)
                gBandSoft = far * 0.2h;
                // Near rock had razor band edges. Along a long, evenly curved ridge the sun's band edge runs straight
                // with the ridge, so it cut the wall as a ruled line, facets flickering across it on one side (eval19
                // d1_s019, d1_s020, d1_s022: "hard straight shading seams"; they stay with the shadows off). A fixed
                // ramp in light terms is wide where the light turns slowly, so a big curve gets a soft terminator, and
                // a pixel or two on a bump, where it turns fast, so the bands stay crisp there (pass 89).
                // (pass 98: on the grained terrain the chips break that line up instead, so the ramp is narrow: a crisp
                // band edge, ragged along the chips)
                // (grainMat: the voxel terrain and the boulders lying on it, which stay put; not the chips, gems and
                // chunks that fly about, as a world-space tile would slide over them)
                half grainMat = step(0.5h, _RockDetail) * step(_NearShrink, 1.5h) * step(_Debris, 0.5h) * step(_Crystal, 0.5h);
                half nearSoft = lerp(0.11h, 0.035h, (half)_RockGrain.x * grainMat);
                gBandSoft = (_SDShadowDebug > 1.5 && _SDShadowDebug < 2.5) ? gBandSoft : max(gBandSoft, nearSoft * step(0.5h, _RockDetail));
                gShadeNeutral = 0.0h;
                half3 n = normalize(i.normalWS);
                half3 albedo = _BaseColor.rgb * i.color.rgb;
                half ao = saturate(i.aoMat.x);
                float3 radialUp = normalize(i.positionWS - _GrumbleCenter.xyz);
                // the finale's broken faces (material 250) are molten core, not crust: no grit, facets or far-off calming
                // (calming turned the core peach and left its ore cells orange: "blocky orange camo")
                half core = step(249.5h, (half)i.aoMat.y) * step(0.5h, _RockDetail);
                half3 digEmit = 0;
                // the voxel terrain's own fields (loose stones and props have none)
                half fieldsOn = step(0.5h, _RockDetail) * step(_NearShrink, 0.5h);
                half oreK = 0.0h;            // this pixel lies in an ore vein (terrain)
                half oreGlow = 0.0h;         // and that vein's glow
                half deepK = 0.0h;           // 0 on the crust .. 1 deep underground: the light falls with depth
                half3 seamEm = 0;            // glowing mineral seams between the deep bands
                float mid = floor(i.aoMat.y + 0.001);
                half3 nL = n;                // the lighting normal: on the terrain, bent by the grain's chips (pass 98)
                half gOn = 0.0h;             // the grain is drawn here (pass 98: the voxel terrain, not the finale's core)
                half gTone = 0.0h, gCurv = 0.0h;
                half gCut = 0.0h;            // broken rock (a cut or the rock under the crust) rather than the old crust
                if (_RockDetail > 0.5h)
                {
                    float3 pw = i.positionWS;
                    float camD = distance(pw, _WorldSpaceCameraPos);
                    half mott = VNoise(pw * 0.11 + mid * 7.3);
                    // the grain (pass 98), on the terrain and its boulders (grainMat). Its tone stands in for the old
                    // value-noise grit.
                    half3 gSlope = 0;
                    half grit;
                    float3 pdx = ddx(pw), pdy = ddy(pw);
                    UNITY_BRANCH if (_RockGrain.x * grainMat > 0.5)
                    {
                        RockGrainAt(pw, pdx, pdy, n, camD, gSlope, gTone, gCurv);
                        gOn = 1.0h - core;
                        gSlope *= gOn; gTone *= gOn; gCurv *= gOn;
                        grit = 0.5h + gTone * 1.6h;
                    }
                    else grit = lerp(VNoise(pw * 1.7 + mid * 3.1), 0.5h, far);     // fine grit aliases far away
                    float oreW = i.ore.w;
                    float depth = i.fld.w;
                    // ragged edges for the province borders and the depth bands (the mottle wobbles them a few metres)
                    // (a gentle wobble: a strong one broke every border into an archipelago of islands, which from the
                    // hub read as camouflage again)
                    float pa = i.fld.x + (mott - 0.5) * 0.06;
                    float pb = i.fld.y + (mott - 0.5) * 0.05;
                    float dd = depth + (mott - 0.5) * 1.4 + (grit - 0.5) * 0.25;
                    // one-pixel edges: derivatives up here, where every pixel of the material takes the same path
                    float oreFw = max(fwidth(oreW), 1e-4);
                    float paFw = max(fwidth(pa), 1e-4), pbFw = max(fwidth(pb), 1e-4);
                    float ddFw = max(fwidth(dd), 1e-3);
                    float mottFw = max(fwidth(mott), 1e-4), gritFw = max(fwidth(grit), 1e-4);
                    float wFw = max(fwidth(i.aoMat.z), 1e-3);        // the wear field (a dug face's rim)
                    float lay = dd * 1.6 + mott * 3.2 + grit * 0.28;
                    float layW = fwidth(lay);
                    if (core < 0.5h)
                    {
                        // (no per-facet brightness jitter on rock any more: with the leaning normals it drew every
                        // triangle, "triangle faceting shows everywhere", eval19; uv0.y's fraction is ignored)
                        half wall = 1.0h - abs(dot(n, (half3)radialUp));
                        half top = saturate(dot(n, (half3)radialUp));
                        half isPad = step(5.5h, mid) * step(mid, 6.5h);
                        // "orbit": the hub's dome camera and the ending see the near side of the rock from 90-100 m
                        half orbit = saturate((camD - 60.0) / 40.0);
                        half nearK = 1.0h - smoothstep(22.0h, 40.0h, (half)camD);
                        // (terrain: the crisp vein below decides; loose stones never carry ore)
                        half isOre = step(6.5h, mid) * (1.0h - fieldsOn);

                        // far off, the vertex rock's weathering drift settles toward the crust's clean hue, keeping its
                        // brightness (it was the "camouflage" from orbit)
                        half lum0 = dot(albedo, half3(0.3h, 0.59h, 0.11h));
                        half3 clean = half3(0.49h, 0.36h, 0.42h);
                        albedo = lerp(albedo, clean * (lum0 / 0.4h), saturate((camD - 35.0) / 55.0) * 0.7h * fieldsOn);

                        // weathering in two faint tones (slow patches, small flecks). (At 7% the nine-metre patches were
                        // the "large blotchy zones that ignore the form", eval19: the form shading below does that work.)
                        half pFw = (half)(mottFw + gritFw * 0.1);
                        half patch = smoothstep(0.56h - pFw, 0.56h + pFw, mott + (grit - 0.5h) * 0.1h);
                        half fleckL = smoothstep(0.7h - gritFw, 0.7h + gritFw, grit);
                        half fleckD = smoothstep(0.7h - gritFw, 0.7h + gritFw, 1.0h - grit);
                        half pk = 0.035h * (1.0h - orbit) * (1.0h - gOn * 0.45h);
                        // (pass 98: the grain carries the flecks)
                        half k = lerp(1.0h - pk, 1.0h + pk, patch) * (1.0h + (fleckL * 0.07h - fleckD * 0.09h) * nearK * (1.0h - gOn));
                        albedo *= lerp(k, 1.0h, isOre * 0.6h);

                        half fresh = 0.0h;           // a dug face (the wear field, cut crisp)
                        if (fieldsOn > 0.5h)
                        {
                            // ── ore: where the vein's edge lies, cut per pixel ──
                            isOre = (half)smoothstep(0.38 - oreFw, 0.38 + oreFw, oreW);
                            // (from orbit the veins settle into the rock: their cells were the hero's "blue blotches", eval14)
                            isOre *= 1.0h - orbit;
                            half heartV = (half)smoothstep(0.45, 0.95, oreW);
                            half3 oreCol = (half3)(i.ore.rgb / max(oreW, 1e-3)) * lerp(0.9h, 1.1h, heartV);
                            oreGlow = (half)saturate(i.color.a / max(oreW, 0.05)) * lerp(0.7h, 1.0h, heartV);
                            oreK = isOre;
                            half oreLine = (half)smoothstep(0.38 - oreFw * 3.2, 0.38 - oreFw * 1.2, oreW) * (1.0h - isOre) * nearK * (1.0h - orbit);

                            // ── the weathered crust: provinces (sand, sage, slate, the home rose) cut crisp. They lie on
                            // the tops; walls and hollows show more of the rock itself, so a zone follows the land ──
                            // (soft up close, crisp from afar: a crisp, ragged border at your feet drew big pale blobs on
                            // the ground, the "blotchy zones" of eval19; from the hub the zones stay clean shapes)
                            float pEw = 0.09 * (1.0 - orbit);
                            half sand = (half)smoothstep(0.3 - max(paFw, pEw), 0.3 + max(paFw, pEw), pa);
                            half sage = (half)smoothstep(0.3 - max(paFw, pEw), 0.3 + max(paFw, pEw), -pa);
                            half slate = (half)smoothstep(0.42 - max(pbFw, pEw), 0.42 + max(pbFw, pEw), pb);
                            half3 one = half3(1.0h, 1.0h, 1.0h);
                            half3 prov = lerp(lerp(lerp(one, half3(1.15h, 1.03h, 0.8h), sand), half3(0.8h, 1.06h, 0.86h), sage), half3(0.78h, 0.88h, 1.16h), slate);
                            prov = lerp(one, prov, (1.0h - isPad) * (1.0h - orbit * 0.25h) * lerp(0.55h, 1.0h, lerp(top, 1.0h, orbit)));

                            // ── a dug face: the wear, cut crisp. Inside, the rock under the skin; a pale lip of broken
                            // crust just outside; a dark line just inside. A dig reads as a hole in stone. ──
                            half lip, innerLine;
                            // (pass 98: the rim's edges run ragged along the grain's chips, as broken rock does)
                            RockWear(i.aoMat.z + gTone * 0.6h * nearK, wFw, fresh, lip, innerLine);
                            // ── under the skin, a new rock about every 5 m (RockBandColor) ──
                            half under = (half)smoothstep(1.2 - ddFw, 1.2 + ddFw, dd);
                            half3 bandCol = RockBandColor(dd, ddFw);
                            // the band's own colour, a quarter toward the rock's own hue, mottled
                            half bl = max(dot(bandCol, half3(0.3h, 0.59h, 0.11h)), 0.02h);
                            half al = max(dot(albedo, half3(0.3h, 0.59h, 0.11h)), 0.02h);
                            half3 inner = lerp(bandCol, albedo * (bl / al), 0.22h) * (0.86h + 0.28h * mott);
                            // freshly broken rock is a shade deeper and richer than old rock
                            inner *= lerp(1.0h, lerp(0.86h, 0.8h, gOn), fresh);
                            // (pass 98) and it darkens as the cut goes down, so a hole reads deep: carved, not stamped
                            inner *= 1.0h - gOn * 0.2h * (half)smoothstep(0.4, 4.5, dd);
                            half interior = max(under, fresh * lerp(1.0h, 0.6h, orbit));
                            gCut = interior;
                            half3 crust = albedo * prov;
                            // spires and boulders stand above the first surface: in the cold slate country they're ice
                            half above = (half)smoothstep(2.0 - ddFw, 2.0 + ddFw, -dd);
                            // (from orbit the ice goes back to slate rock: a sunlit white spire on the hub's Grumble
                            // read as a white chip on its cheek)
                            half ice = above * slate * (1.0h - orbit * 0.85h);
                            crust = lerp(crust, half3(0.6h, 0.78h, 0.93h) * k, ice);
                            albedo = lerp(crust, inner, interior);
                            // the lip of broken crust catches the light; the line inside the cut is dark (near only)
                            // (only where the hole broke the first crust: a deep wall the blast reached at the end of its
                            // wear, or a geode's old hollow, got the pale crust as "lip" and read as flat lilac cut-outs)
                            half rimK = (1.0h - orbit) * (1.0h - isPad) * (1.0h - under);
                            // (pass 98: a brighter band, the cut's lip reads at dig distance)
                            albedo = lerp(albedo, crust * lerp(1.3h, 1.45h, gOn) + lerp(half3(0.03h, 0.025h, 0.02h), half3(0.05h, 0.042h, 0.032h), gOn), lip * lerp(0.85h, 1.0h, gOn) * rimK);
                            albedo *= 1.0h - innerLine * lerp(0.42h, 0.5h, gOn) * rimK;

                            deepK = (half)smoothstep(1.0, 10.0, depth);
                            gShadeNeutral = deepK * 0.85h + (half)smoothstep(0.5, 2.5, depth) * 0.15h;
                            // glowing mineral seams where one rock meets the next (walls only: a floor lying along a
                            // boundary would light up whole)
                            half seamW = smoothstep(0.35h, 0.7h, wall) * nearK;
                            if (seamW > 0.001h && dd > 4.0)
                            {
                                half s1 = (half)(1.0 - smoothstep(0.0, 0.07 + ddFw, abs(dd - 5.0)));
                                half s2 = (half)(1.0 - smoothstep(0.0, 0.09 + ddFw, abs(dd - 10.0)));
                                half s3 = (half)(1.0 - smoothstep(0.0, 0.1 + ddFw, abs(dd - 15.0)));
                                half s4 = (half)(1.0 - smoothstep(0.0, 0.1 + ddFw, abs(dd - 20.0)));
                                half s5 = (half)(1.0 - smoothstep(0.0, 0.1 + ddFw, abs(dd - 25.0)));
                                half s6 = (half)(1.0 - smoothstep(0.0, 0.1 + ddFw, abs(dd - 30.0)));
                                seamEm = (half3(1.0h, 0.62h, 0.34h) * s1 * 0.6h + half3(0.25h, 0.95h, 0.85h) * s2 + half3(1.0h, 0.42h, 0.8h) * s3
                                        + half3(1.0h, 0.66h, 0.3h) * s4 + half3(1.0h, 0.36h, 0.3h) * s5 + half3(1.0h, 0.5h, 0.2h) * s6) * seamW * 0.85h;
                            }

                            // ── ore: rock studded with cut gems with glowing rims (OreGems), not a flat fill ("ore veins
                            // are flat-painted slabs or paper-cutout polygons", eval19) ──
                            half3 vein = oreCol;
                            if (isOre > 0.001h)
                            {
                                // the host: the rock round it, a shade darker and stained by the ore (darker still, the
                                // big veins by the pad read as dark slabs with spots)
                                half3 host = albedo * 0.68h + oreCol * 0.07h;
                                half gemFar = (half)smoothstep(22.0, 40.0, camD);       // (past 40 m a gem is a few pixels)
                                half facet, gRim, socket;
                                half gem = 0.0h;
                                if (gemFar < 0.999h)
                                    gem = OreGems(pw, lerp(0.45h, 0.9h, heartV), camD * 0.0013 + 0.002, facet, gRim, socket);
                                else { facet = 1.0h; gRim = 0.0h; socket = 0.0h; }
                                half3 gemCol = oreCol * facet * lerp(1.0h, 1.15h, heartV);
                                vein = lerp(host * (1.0h - socket * 0.5h), gemCol, gem);
                                // far away the gems are a few pixels: an even mix
                                vein = lerp(vein, lerp(host, oreCol, 0.5h), gemFar);
                                // a gem lights itself a little, facet by facet, so it reads in a dark tunnel too, and its
                                // rim glows
                                half nearG = (1.0h - gemFar) * isOre;
                                seamEm += oreCol * (gRim * (0.8h + oreGlow * 1.2h) + gem * facet * (0.12h + oreGlow * 0.3h)) * nearG;
                                // the glow lives in the gems; the host only smoulders
                                oreGlow *= lerp(lerp(0.15h, 1.0h, gem), 0.6h, gemFar);
                            }
                            albedo = lerp(albedo * (1.0h - oreLine * 0.5h), vein, isOre);
                        }

                        // ── the grain (pass 98): plates, chips, cracks, worn edges and grit, and the chips' tilt in the
                        // light. A fresh cut shows them hardest; ore veins keep most of their gems' look; not the pad ──
                        if (gOn > 0.5h)
                        {
                            half gk = (1.0h - isOre * 0.6h) * (1.0h - isPad);
                            albedo = GrainAlbedo(albedo, gTone * gk, gCurv * gk, gCut);
                            nL = normalize(n - gSlope * (gk * lerp(0.6h, 1.0h, gCut)));
                        }

                        // strata: the rock was laid down in layers along its first surface, about 60 cm thick, wavy and
                        // ragged-edged, each one of three tones (the darker ones a touch cooler) with a dark seam under
                        // it. Walls show them, a fresh cut most of all. Up close only, so from orbit they never draw the
                        // concentric discs of eval1.
                        // (pass 98: a fresh cut shows its layers on gentler slopes too, as rings round a dug bowl)
                        half strataWall = lerp(smoothstep(0.3h, 0.75h, wall), smoothstep(0.12h, 0.45h, wall), fresh * gOn);
                        half strataK = strataWall * (1.0h - smoothstep(30.0h, 60.0h, (half)camD)) * (1.0h - isOre) * (1.0h - isPad)
                                     * lerp(0.75h, 1.15h, fresh);
                        if (strataK > 0.001h)
                        {
                            float li = floor(lay);
                            half lh = (half)frac(li * 0.7548777 + mid * 0.5698403 + frac(li * 0.1313) * 3.7);
                            half tone3 = lh < 0.4h ? 1.0h : (lh < 0.72h ? 0.78h : 0.6h);
                            half3 layc = tone3 * lerp(half3(1.0h, 1.0h, 1.0h), half3(0.94h, 0.95h, 1.07h), (1.0h - tone3) * 2.5h);
                            float lf = frac(lay);
                            half seam = 1.0h - (half)smoothstep(0.0, 0.09 + layW, lf);
                            albedo *= lerp(half3(1.0h, 1.0h, 1.0h), layc * (1.0h - seam * lerp(0.5h, 0.62h, gOn)), saturate(strataK));
                            // (pass 98) fine bedding inside each layer: a thin dark line every 20 cm or so, broken where
                            // the grain's chips are light
                            if (gOn > 0.5h)
                            {
                                float lf3 = frac(lay * 3.0);
                                half bed = (1.0h - (half)smoothstep(0.07, 0.07 + layW * 4.0, lf3)) * (half)step(gTone, 0.03h);
                                albedo *= 1.0h - bed * 0.3h * saturate(strataK);
                            }
                        }

                        // stone grain: the fine grit, pushed harder up close, breaks up every big face (no flat slabs).
                        // (A second, metre-scale value noise here cost a measurable slice of the frame, bot A/B.)
                        half grainK = (1.0h - smoothstep(18.0h, 45.0h, (half)camD)) * (1.0h - isPad) * (1.0h - isOre * 0.7h) * (1.0h - gOn);
                        albedo *= lerp(1.0h, 0.9h + grit * 0.2h, grainK);

                        // pockmarks: little old impact pits peppering the crust up close (dark, a pixel-sharp edge)
                        // (pass 98: the grain has its own small pits; these 30 cm dark ovals read as blotches)
                        if (nearK > 0.01h && fresh < 0.5h && gOn < 0.5h)
                        {
                            float3 q = pw * 1.6;
                            float3 cell = floor(q);
                            half hh = (half)Hash31(cell + mid * 13.1);
                            // (one cell in five holds a pit: the rest skip the work; cells are 60 cm, so a pixel quad agrees)
                            if (hh >= 0.8h && isOre < 0.5h && isPad < 0.5h)
                            {
                                float3 cc = 0.3 + 0.4 * frac(float3(hh * 13.7, hh * 71.3, hh * 37.1));
                                half pr = 0.09h + 0.09h * frac(hh * 91.7h);
                                half rr = (half)length(frac(q) - cc);
                                half aa = (half)(camD * 0.0017 + 0.012);
                                half pit = 1.0h - smoothstep(pr - aa, pr + aa, rr);
                                // (a darker bowl inside a thin lighter lip: a tiny crater, not a stain)
                                half lip2 = (1.0h - smoothstep(pr * 1.4h - aa, pr * 1.4h + aa, rr)) - pit;
                                albedo *= 1.0h - (pit * 0.24h - lip2 * 0.12h) * nearK;
                            }
                        }

                        // the colour follows the form. Small: ridges catch a lighter edge and creases sit in shade (the
                        // mesher's 1 m convexity, cut crisp). Large: the 2.5 m cavity darkens hollows, cracks and the
                        // floors of pits and lights crests and lips, as a painter would, so a slope reads as carved stone
                        // (soft now: cut crisp, the one-metre field drew angular light patches along the triangles)
                        half ridge = (half)smoothstep(0.12, 0.7, i.fld.z) * fieldsOn * lerp(1.0h, 0.4h, orbit);
                        half crease = (half)smoothstep(0.12, 0.7, -i.fld.z) * fieldsOn * lerp(1.0h, 0.5h, orbit);
                        albedo = lerp(albedo, albedo * 1.2h + half3(0.03h, 0.024h, 0.016h), ridge * (1.0h - isOre * 0.6h) * (1.0h - isPad));
                        albedo *= lerp(half3(1.0h, 1.0h, 1.0h), half3(0.8h, 0.77h, 0.9h), crease * (1.0h - isPad));
                        half formK = fieldsOn * lerp(1.0h, 0.45h, orbit) * (1.0h - isPad);
                        half cav = (half)i.aoMat.w;
                        half hollowK = smoothstep(0.06h, 0.62h, cav) * formK;
                        half crestK = smoothstep(0.1h, 0.55h, -cav) * formK;
                        // (pass 98) shaped occlusion, not smudges: the hollows step into shade in two crisp steps whose
                        // edges follow the grain's chips; crests one step lighter. Soft again far off, where the steps
                        // would be a few pixels of noise.
                        half cw = 0.025h + (half)far * 0.3h + orbit * 0.2h;
                        if (gOn > 0.5h)
                        {
                            half cg = cav + gTone * 0.55h;
                            hollowK = (smoothstep(0.14h - cw, 0.14h + cw, cg) * 0.55h + smoothstep(0.4h - cw, 0.4h + cw, cg) * 0.45h) * formK;
                            crestK = smoothstep(0.22h - cw, 0.22h + cw, -cg) * formK;
                        }
                        albedo *= lerp(half3(1.0h, 1.0h, 1.0h), half3(0.62h, 0.6h, 0.76h), hollowK);
                        albedo = lerp(albedo, albedo * 1.2h + half3(0.025h, 0.02h, 0.014h), crestK * (1.0h - isOre * 0.5h));

                        // creases and the floors of pits close by sit in a cool dark: the baked occlusion paints them
                        // (near only: from far away dimples read as "star-shaped notches", eval14)
                        half crev = 1.0h - smoothstep(0.42h, 0.93h, ao);
                        if (gOn > 0.5h)
                        {
                            half ag = ao - gTone * 0.3h;
                            crev = (1.0h - smoothstep(0.82h - cw, 0.82h + cw, ag)) * 0.5h + (1.0h - smoothstep(0.6h - cw, 0.6h + cw, ag)) * 0.5h;
                        }
                        crev *= 1.0h - smoothstep(30.0h, 55.0h, (half)camD);
                        albedo *= lerp(half3(1.0h, 1.0h, 1.0h), half3(0.66h, 0.64h, 0.82h), crev);
                        // a new bite stays a shade darker for a few seconds, its heart cooling from hot to an ember.
                        // (Fresh cuts once kept a pale lip ring for half a minute; in a tunnel every bite's sphere crossed
                        // the walls, and a dozen of them stacked into ghost rings over everything: eval12/13 "ring
                        // smears". The wear field marks broken rock after that.)
                        albedo = DigScars(pw, albedo, digEmit);       // a fresh bite's hollow and hot heart (FX)
                        albedo = ImpactMarks(pw, albedo);             // a blast's or a shell's scorch (FX, pass 101)
                        // the landing pad (material 6): deck plates on top, a built plinth down its sides
                        if (isPad > 0.5h) albedo = PadPlinth(albedo, pw, top, depth, camD, orbit);
                        // sun-kissed tops: faces that look "up" off the asteroid are a touch warmer and lighter
                        albedo = lerp(albedo, albedo * half3(1.12h, 1.06h, 0.96h), top * top * (1.0h - isOre) * (1.0h - fresh * 0.6h));
                        // (from far off, dark rock settles toward a cool violet, not a dark peach: dark peach is brown,
                        // and craters read as "burn smudges" from orbit, eval16)
                        half lum = dot(albedo, half3(0.3h, 0.59h, 0.11h));
                        half dark = (1.0h - smoothstep(0.06h, 0.2h, lum)) * saturate((camD - 35.0) / 55.0) * (1.0h - isOre);
                        albedo = lerp(albedo, half3(0.58h, 0.52h, 0.82h) * (lum / 0.55h), dark * 0.7h);
                    }
                }
                // gem clusters (OreCrystals): every facet edge glows, brightest toward the tip (pass 91)
                if (_Crystal > 0.5h) seamEm += CrystalRims(i.fld, albedo, i.color.a);
                // (pass 90: on the terrain the sun's shadow is looked up a little toward the sun, so the facets
                // don't shadow each other where it grazes; SunShadowPos in DeepLight.hlsl)
                Light mainLight = SunLight(SunShadowPos(i.positionWS, n, step(0.5h, _RockDetail)), n);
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
                half3 col = ShadeLight(mainLight, albedo, nL) * lerp(caveFloor, 1.0h, cave) * ssao.directAmbientOcclusion;
                // light in the deep (pass 90, DeepLight.hlsl): the deeper the rock, the cooler and darker its shade.
                // Rock the sun really reaches (down a shaft) keeps the sun.
                half sunReach = smoothstep(0.2h, 0.8h, mainLight.shadowAttenuation) * mainLight.distanceAttenuation;
                // each chip takes the sun on its own, a crisp step lighter or darker (pass 98)
                col *= 1.0h + GrainFacet(n, nL, mainLight.direction) * (0.18h * gOn) * sunReach;
                half dk = DeepK((half)i.fld.w, ao, fieldsOn, far);
                // (the cut-away's cross-section is rock seen from inside: no sun, and at least as deep as Pip)
                if (capK > 0.5h) { sunReach = 0.0h; dk = max(dk, (half)(_DeepLight.x * _DeepLight.y)); }
                half3 deepShade = DeepShade(dk);
                col *= lerp(deepShade, half3(1.0h, 1.0h, 1.0h), sunReach);
                half nearShade = NearShadeK(n, mainLight.direction, sunReach, far, step(0.5h, _RockDetail));

                // ambient (spherical harmonics) keeps caves readable, but much dimmer deep inside
                // (and it falls with depth: below the crust the sky's violet wash dims, so the lamp and the glowing
                // seams carry a deep tunnel; eval17 "caves are lit the same flat purple as the surface")
                // (pass 90: the deep shade replaces the flat 58%: cooler as well as darker, and by the rock's own depth)
                half3 depthLight = _DeepLight.y > 0.5 ? deepShade : (half3)lerp(1.0h, 0.58h, deepK);
                half3 skyAmb = SampleSH(nL);
                skyAmb = lerp(skyAmb, (half3)Luminance(skyAmb), gShadeNeutral * 0.8h);
                col += albedo * skyAmb * 0.42h * lerp(0.12h, 1.0h, ao * ao) * ssao.indirectAmbientOcclusion * depthLight;
                half hemi = dot(nL, (half3)radialUp) * 0.5h + 0.5h;
                col += albedo * lerp(half3(0.05h, 0.045h, 0.06h), half3(0.13h, 0.125h, 0.12h), hemi) * lerp(0.25h, 1.0h, ao) * _RockDetail * depthLight;
                col += albedo * DeepFloor(dk);   // (pass 90: dark, never black)

                // the headlamp: a warm lantern with a toy-like falloff (an inverse-square point light was a tenth as
                // bright 3 m out, so tunnels stayed purple murk). Smooth, not banded: in a crater the bands drew
                // concentric rings round Pip that read as ghost arcs over the ground (eval12 d1_s011, d1_s020).
                // Pass 90: carried at Pip's shoulder, amber, with a tighter reach, so it makes a pool round Pip that falls
                // off into the dark (from beside the lens it lit every wall in view alike: eval19's flat purple void)
                col += LampAlbedo(albedo) * LampLight(i.positionWS, nL, mainLight.shadowAttenuation * cave, _RockDetail) + LampHaze(i.positionWS);
                // the way out glows (and floods with light in a sun sneeze), and ore lights the rock round it
                col += albedo * WindowLight(i.positionWS, n) * (1.0h - 0.8h * sunReach);
                col += albedo * (_SneezeSun.rgb * sunReach + SneezeBounce(ao, (half)i.fld.w * fieldsOn, sunReach));
                col += albedo * OreLights(i.positionWS, n) * lerp(0.4h, 1.0h, max(dk, 1.0h - sunReach));

                #if defined(_ADDITIONAL_LIGHTS)
                    InputData inputData = (InputData)0;
                    inputData.positionWS = i.positionWS;
                    inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                    uint count = GetAdditionalLightsCount();
                    half3 addStart = col;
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
                    // (pass 90: the nebula's bounce doesn't reach the deep, and it no longer greys near shaded rock)
                    col = addStart + (col - addStart) * deepShade * (1.0h - 0.6h * nearShade);
                #endif

                // rim light
                half3 v = normalize(GetWorldSpaceViewDir(i.positionWS));
                half rim = pow(1.0h - saturate(dot(n, v)), _RimPower) * _RimStrength;
                rim *= 1.0h - 0.8h * nearShade;   // (pass 90: the terrain's rim lifted near shade into a milky haze)
                half rimGate = (0.35h + 0.65h * mainLight.shadowAttenuation) * ao;
                // Pip's rim (pass 90): in shade and underground it no longer dims with the sun, and it turns a cool cyan
                // against the warm lantern, so Pip stands off the rock in every frame
                half heroK = _HeroRim * (half)_DeepLight.y * saturate(max(dk * 1.5h, 1.0h - sunReach));
                col += lerp(_RimColor.rgb, half3(0.5h, 0.86h, 1.0h), heroK) * rim * lerp(rimGate, 1.7h, heroK);

                // ── loose rock and gems (pass 83) ──
                // dig chips and blast boulders are lit like the rock they came from. The terrain gets a sky fill, the
                // full headlamp and the dig glow; the chips had only the sun and a third of the lamp, so in shade
                // they rendered as near-black polygons beside the tool (eval18 d1_s024, d2_s032, d4_s059).
                if (_Debris > 0.5h)
                {
                    half hemiD = dot(n, (half3)radialUp) * 0.5h + 0.5h;
                    col += albedo * (lerp(half3(0.05h, 0.045h, 0.06h), half3(0.13h, 0.125h, 0.12h), hemiD) + 0.1h) * deepShade;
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
                // (the terrain's vertex alpha is its ore glow × the vein weight: the glow belongs to the crisp vein,
                // and the deep Heartshell keeps its faint ember)
                half heart = step(4.5h, (half)mid) * step((half)mid, 5.5h) * 0.118h;
                half em = (fieldsOn > 0.5h && core < 0.5h ? lerp(heart, oreGlow, oreK) : i.color.a) * _VertexEmission;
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
                col += seamEm;
                col += digEmit;
                // (rock and crystals only: a ring of light washing over Pip reads as a glitch)
                half oreMask = fieldsOn > 0.5h ? saturate(oreGlow * 4.0h) * oreK : saturate(i.color.a * 4.0h);
                col *= lerp(half3(1.0h, 1.0h, 1.0h), ScanInk(i.positionWS), saturate(_RockDetail + oreMask));
                col += Pulses(i.positionWS, oreMask) * saturate(_RockDetail + oreMask);

                // where the tunnel cut-away opens the rock: a cut section a shade darker than the walls round it, so it
                // reads as cut, not as more tunnel, and a thin dark line along the cut (it was a warm glowing ring)
                col *= lerp(1.0h, 0.8h, capK);
                col = CutEdgeInk(col, cutRim);
                // (pass 100: a gentle fog in the deep, so a tunnel recedes into the dark: DeepLight.hlsl)
                col = CaveFog(col, i.positionWS, sunReach);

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
        // On the voxel terrain, while a tunnel cut-away is open, this pass is the section cap's count instead (pass 100,
        // CutCap.hlsl): every terrain surface past the plane flips stencil bit 0, both sides, no depth test, no colour.
        // An odd count means the plane lies inside rock at that pixel. (Mats.Terrain sets the render state below.)
        Pass
        {
            Name "Outline"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull [_OutlineCull]
            ZWrite [_OutlineZWrite]
            ZTest [_OutlineZTest]
            ColorMask [_OutlineColorMask]
            Stencil { Ref 1 WriteMask [_CutStencilWrite] Comp Always Pass [_CutStencilPass] }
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
                if (CutParityPass())
                {
                    // the section cap's count: the terrain as it is (the fragment drops what lies before the plane)
                    o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                    o.positionCS = TransformWorldToHClip(o.positionWS);
                    return o;
                }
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
                if (CutParityPass()) return 0;        // (colour masked: only the stencil flips)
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
