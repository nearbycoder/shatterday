// Shatterday hub art (pass 97): the Turnip room's painted pictures, screens and lettering.
// - Textured, lit the way Shatterday/Toon lights a plain prop (banded half-lambert main light with its shadow ramp,
//   the sky's SH ambient, banded additional lights, a soft rim), so a painting hangs in the same light as its wall
// - _Glow adds the picture as emission (monitor screens)
// - _SDF: the texture's red channel is a signed distance field (Lilita One glyphs, tools/art/hub_art.py); lettering is
//   cut at 0.5 with a one-pixel fwidth edge, so signs stay crisp at any size, with an optional ink outline
// - vertex colours (sRGB) tint the picture or colour the letters
Shader "Shatterday/HubArt"
{
    Properties
    {
        _BaseMap ("Picture (or SDF in R)", 2D) = "white" {}
        _BaseColor ("Tint", Color) = (1,1,1,1)
        _Glow ("Emission from the picture", Range(0,3)) = 0
        _ShadowTint ("Shadow Tint", Color) = (0.42,0.36,0.62,1)
        _Bands ("Light Bands", Range(1,6)) = 3
        _RimColor ("Rim Color", Color) = (1,0.86,0.75,1)
        _RimStrength ("Rim Strength", Range(0,1)) = 0.2
        [Toggle(_SDF)] _UseSDF ("Signed distance field lettering", Float) = 0
        _OutlineColor ("SDF outline colour", Color) = (0.23,0.17,0.24,1)
        _OutlineWidth ("SDF outline width (distance units)", Range(0,0.25)) = 0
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
        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half _Glow;
            half4 _ShadowTint;
            half _Bands;
            half4 _RimColor;
            half _RimStrength;
            half4 _OutlineColor;
            half _OutlineWidth;
        CBUFFER_END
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
            #pragma shader_feature_local _SDF
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                half4  color      : COLOR;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                half4  color      : TEXCOORD2;
                float2 uv         : TEXCOORD3;
                half   fog        : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings vert (Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                #if defined(UNITY_COLORSPACE_GAMMA)
                o.color = v.color;
                #else
                o.color = half4(SRGBToLinear(v.color.rgb), v.color.a);
                #endif
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half Band(half x)
            {
                half b = max(1.0h, _Bands);
                half bx = saturate(x) * b;
                half fl = floor(bx);
                return (fl + smoothstep(0.499h, 0.501h, bx - fl)) / b;
            }

            // the same light as a plain Toon prop (Toon.shader ShadeLight, the SH ambient and the additional lights)
            half3 Shade(half3 albedo, half3 n, float3 posWS, float4 posCS)
            {
                Light mainLight = GetMainLight(TransformWorldToShadowCoord(posWS));
                half ndl = dot(n, mainLight.direction) * 0.5h + 0.5h;
                half sh = smoothstep(0.2h, 0.8h, mainLight.shadowAttenuation) * mainLight.distanceAttenuation;
                half3 shadowCol = albedo * lerp((half3)Luminance(_ShadowTint.rgb), _ShadowTint.rgb, 0.55h);
                half3 col = lerp(shadowCol, albedo, Band(ndl) * sh) * mainLight.color;
                col += albedo * SampleSH(n) * 0.42h;
                #if defined(_ADDITIONAL_LIGHTS)
                    InputData inputData = (InputData)0;
                    inputData.positionWS = posWS;
                    inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(posCS);
                    uint count = GetAdditionalLightsCount();
                    #if USE_CLUSTER_LIGHT_LOOP
                    UNITY_LOOP for (uint li = 0; li < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); li++)
                    {
                        Light l = GetAdditionalLight(li, posWS, half4(1,1,1,1));
                        half d = saturate(dot(n, l.direction) * 0.5h + 0.5h) * l.distanceAttenuation * l.shadowAttenuation;
                        col += albedo * l.color * Band(d);
                    }
                    #endif
                    LIGHT_LOOP_BEGIN(count)
                        Light l = GetAdditionalLight(lightIndex, posWS, half4(1,1,1,1));
                        half d = saturate(dot(n, l.direction) * 0.5h + 0.5h) * l.distanceAttenuation * l.shadowAttenuation;
                        col += albedo * l.color * Band(d);
                    LIGHT_LOOP_END
                #endif
                half3 v = normalize(GetWorldSpaceViewDir(posWS));
                half rim = pow(1.0h - saturate(dot(n, v)), 3.0h) * _RimStrength;
                col += _RimColor.rgb * rim * (0.35h + 0.65h * mainLight.shadowAttenuation);
                return col;
            }

            half4 frag (Varyings i, FRONT_FACE_TYPE isFront : FRONT_FACE_SEMANTIC) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                half3 n = normalize(i.normalWS) * (IS_FRONT_VFACE(isFront, 1.0h, -1.0h));
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv);
                half3 albedo;
                half alpha;
                #if defined(_SDF)
                    // the distance lives in red, 0.5 on the glyph's edge; fwidth gives a one-pixel soft edge at any scale
                    half d = tex.r;
                    half w = max(fwidth(d) * 0.75h, 1e-4h);
                    half face = smoothstep(0.5h - w, 0.5h + w, d);
                    half edge = smoothstep(0.5h - _OutlineWidth - w, 0.5h - _OutlineWidth + w, d);
                    albedo = lerp(_OutlineColor.rgb, _BaseColor.rgb * i.color.rgb, face);
                    alpha = (_OutlineWidth > 0.001h ? edge : face) * i.color.a * _BaseColor.a;
                    clip(alpha - 0.004h);
                #else
                    albedo = tex.rgb * _BaseColor.rgb * i.color.rgb;
                    alpha = tex.a * _BaseColor.a * i.color.a;
                #endif
                half3 col = Shade(albedo, n, i.positionWS, i.positionCS);
                col += albedo * _Glow;
                col = MixFog(col, i.fog);
                return half4(col, alpha);
            }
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
            struct A { float4 positionOS : POSITION; };
            struct V { float4 positionCS : SV_POSITION; };
            V DVert (A v) { V o; o.positionCS = TransformObjectToHClip(v.positionOS.xyz); return o; }
            half DFrag (V i) : SV_Target { return i.positionCS.z; }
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
            struct A { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct V { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; };
            V NVert (A v) { V o; o.positionCS = TransformObjectToHClip(v.positionOS.xyz); o.normalWS = TransformObjectToWorldNormal(v.normalOS); return o; }
            half4 NFrag (V i) : SV_Target { return half4(NormalizeNormalPerPixel(i.normalWS), 0); }
            ENDHLSL
        }
    }
    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
