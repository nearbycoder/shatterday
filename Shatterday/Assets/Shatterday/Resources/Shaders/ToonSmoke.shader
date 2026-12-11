// Pass 101: cartoon smoke, dust, fire and sparks (FX's toon particles). Loaded from Resources so the player includes it.
//
// Smoke and fire are camera-facing quads drawn from a 2x2 atlas of lumpy clouds (tools/art/toon_smoke.py):
//   R shape (inside distance to the outline), G light (each lump lit from the upper left, lumps in front shadowing
//   the ones behind), B dissolve noise, A crease lines where a front lump overlaps the one behind.
// The shader cuts them with hard toon edges: a crisp silhouette with an ink outline, a two-tone fill, and over its
// life the puff grows (the particle's size curve) and is eaten away into wisps and holes (the dissolve), so a puff
// of dust never reads as a ball (eval20: "untextured cotton-ball spheres", "stacked grey balls").
// Fire (mode 1) burns down inside the puff: the hot part shrinks toward the heart of each lump and leaves smoke.
// Sparks (mode 2) are crisp needles: a diamond with a white-hot core, stretched along the flight by the renderer.
//
// Vertex streams (FX.ToonStreams): POSITION, COLOR (already linear: shown as given), TEXCOORD0 = uv, age 0-1,
// stable random; TEXCOORD1 = the particle's centre and size. The colour is the light at the spot (FX.SpotLight):
// the quad is unlit, so in a tunnel it is handed a dim colour and never glows.
Shader "Shatterday/ToonSmoke"
{
    Properties
    {
        _MainTex ("Cloud atlas", 2D) = "black" {}
        _ShadeTint ("Shade side tint", Color) = (0.6, 0.56, 0.78, 1)
        _InkTint ("Ink tint", Color) = (0.32, 0.25, 0.4, 1)
        _FireColor ("Fire", Color) = (1, 0.5, 0.14, 1)
        _CoreColor ("Fire core", Color) = (1, 0.93, 0.62, 1)
        _EmberColor ("Fire rim and ink", Color) = (0.55, 0.14, 0.07, 1)
        _ShadeCut ("Light cut", Float) = 0.5
        _InkWidth ("Ink width (shape units)", Float) = 0.1
        _Erode ("Dissolve by the end of life", Float) = 1.1
        _Mode ("0 smoke, 1 fire, 2 spark", Float) = 0
        _Boost ("HDR boost (fire core, sparks)", Float) = 1
        _Pull ("Pull toward the lens (sizes)", Float) = 0.35
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src Blend", Float) = 5
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst Blend", Float) = 10
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }
        Pass
        {
            Blend [_SrcBlend] [_DstBlend]
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _ShadeTint, _InkTint, _FireColor, _CoreColor, _EmberColor;
                half _ShadeCut, _InkWidth, _Erode, _Mode, _Boost, _Pull;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
                float4 uv : TEXCOORD0;        // uv, age (0-1), stable random
                float4 centre : TEXCOORD1;    // particle centre, size
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                half3 data : TEXCOORD1;       // age, random, near-lens fade
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 pw = TransformObjectToWorld(v.positionOS.xyz);
                o.color = v.color;
                o.data = half3(v.uv.z, v.uv.w, 1.0h);
                if (_Mode < 1.5)
                {
                    // a puff sits a little in front of where it was born, so a puff born on a rock face isn't sliced
                    // flat by it (never past the lens)
                    float3 toCam = _WorldSpaceCameraPos - v.centre.xyz;
                    float dc = length(toCam);
                    pw += toCam / max(dc, 1e-3) * min(v.centre.w * _Pull, dc * 0.3);
                    // thin right at the lens: a puff over the camera is a wall of colour
                    o.data.z = (half)saturate((dc - 0.8) / 0.9);
                    // one of the four clouds, mirrored for half the puffs
                    float r = v.uv.w;
                    float tile = floor(frac(r * 3.71) * 4.0);
                    float2 uv = v.uv.xy;
                    if (frac(r * 7.13) > 0.5) uv.x = 1.0 - uv.x;
                    o.uv = (uv + float2(fmod(tile, 2.0), floor(tile * 0.5))) * 0.5;
                }
                else o.uv = v.uv.xy;
                o.positionCS = TransformWorldToHClip(pw);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                if (_Mode > 1.5)
                {
                    // a spark: a crisp diamond (a needle once stretched), white-hot at the heart
                    float2 q = abs(i.uv - 0.5) * 2.0;
                    half d = (half)(q.x + q.y);
                    half a = 1.0h - smoothstep(0.78h, 1.0h, d);
                    half core = 1.0h - smoothstep(0.2h, 0.55h, d);
                    half3 c = lerp(i.color.rgb, half3(1.0h, 0.98h, 0.92h), core) * _Boost;
                    return half4(c, a * i.color.a);
                }
                half4 t = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                half age = i.data.x, rnd = i.data.y;
                // the dissolve: a touch at birth (the puff pops out of nothing), none through its prime, then it is
                // eaten away from the rim and in holes where the noise is high
                half grow = saturate((age - 0.28h) / 0.72h);
                half e = _Erode * pow(grow, 1.4h) * (0.85h + 0.3h * rnd) + 0.3h * saturate(1.0h - age / 0.08h);
                half D = t.r - e * (0.3h + 0.95h * t.b);
                const half cut = 0.05h;
                half aa = max(fwidth(D), 0.004h);
                half alpha = smoothstep(cut - aa, cut + aa, D);
                if (alpha <= 0.001h) discard;
                // the ink: a band just inside the outline (at least a pixel or so wide however small the puff),
                // and the creases where a front lump overlaps the one behind. A puff only a few pixels across
                // inks lighter: at full strength a far trail was a chain of black beads (smoke_t2/12b).
                half inkW = max(_InkWidth, aa * 1.6h);
                half ink = 1.0h - smoothstep(cut + inkW - aa, cut + inkW + aa, D);
                half tiny = saturate((aa - 0.05h) / 0.2h);
                ink = max(ink, t.a * 0.9h * (1.0h - e * 0.6h) * (1.0h - tiny));
                ink *= 1.0h - tiny * 0.55h;
                // two tones: the light cut follows every lump
                half aaG = max(fwidth(t.g), 0.004h);
                half lit = smoothstep(_ShadeCut - aaG, _ShadeCut + aaG, t.g + e * 0.1h);
                half3 base = i.color.rgb;
                half3 fill = lerp(base * _ShadeTint.rgb, base, lit);
                half3 inkC = base * _InkTint.rgb;
                if (_Mode > 0.5)
                {
                    // fire: the hot part shrinks toward the heart of each lump as it ages, a bright core inside it
                    // and a dark ember rim round it, and what it leaves is the smoke
                    half heatCut = saturate((age - 0.04h) / 0.5h) * 1.1h;
                    half q = t.r * 0.65h + t.g * 0.45h;
                    half aq = max(fwidth(q), 0.004h);
                    half hot = smoothstep(heatCut - aq, heatCut + aq, q);
                    half core = smoothstep(heatCut + 0.22h - aq, heatCut + 0.22h + aq, q);
                    half3 fc = lerp(_FireColor.rgb, _CoreColor.rgb, core) * _Boost;
                    half rim = smoothstep(heatCut - 0.12h - aq, heatCut - 0.12h + aq, q) * (1.0h - hot);
                    fill = lerp(fill, _EmberColor.rgb, rim * 0.7h);
                    fill = lerp(fill, fc, hot);
                    inkC = lerp(inkC, _EmberColor.rgb * 0.9h, hot);
                    ink *= 1.0h - hot * 0.5h;
                }
                half3 c = lerp(fill, inkC, ink);
                return half4(c, alpha * i.color.a * i.data.z);
            }
            ENDHLSL
        }
    }
}
