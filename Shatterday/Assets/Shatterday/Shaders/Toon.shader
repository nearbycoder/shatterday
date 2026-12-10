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
        CBUFFER_END

        // Tunnel cut-away (set by ThirdPersonCamera): terrain between the camera and Pip is dissolved
        // so the camera can stay back in narrow tunnels. _CutCam.xyz = camera, .w = on (0..1 blend);
        // _CutPip.xyz = Pip's chest, .w = cut radius at the camera end.
        float4 _CutCam;
        float4 _CutPip;
        void CutawayClip(float3 posWS, float4 positionCS)
        {
            if (_Cutaway < 0.5h || _CutCam.w < 0.01) return;
            float3 a = _CutCam.xyz;
            float3 ab = _CutPip.xyz - a;
            float t = dot(posWS - a, ab) / max(dot(ab, ab), 1e-4);
            if (t > 0.95) return;                                    // never cut the rock Pip stands in, or beyond
            t = saturate(t);
            float d = distance(posWS, a + ab * t);
            float r = lerp(_CutPip.w, 0.75, t) * _CutCam.w;         // wide at the camera, narrow near Pip
            float dither = frac(52.9829189 * frac(dot(positionCS.xy, float2(0.06711056, 0.00583715))));
            clip(d - r + (dither - 0.5) * 0.4);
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

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                half4  color      : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                half4  color      : TEXCOORD2;
                half   fog        : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings vert (Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                #if defined(_VERTEX_COLOR)
                    // vertex colours are authored in sRGB (Color32 palette); convert for linear lighting
                    #if defined(UNITY_COLORSPACE_GAMMA)
                    o.color = v.color;
                    #else
                    o.color = half4(SRGBToLinear(v.color.rgb), v.color.a);
                    #endif
                #else
                    o.color = half4(1,1,1,0);
                #endif
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            half Band(half x)
            {
                half b = max(1.0h, _Bands);
                return floor(saturate(x) * b + 0.5h) / b;
            }

            half3 ShadeLight(Light light, half3 albedo, half3 n)
            {
                half ndl = dot(n, light.direction) * 0.5h + 0.5h;      // half-lambert for soft toy look
                half atten = light.shadowAttenuation * light.distanceAttenuation;
                half lit = Band(ndl * atten);
                half3 shadowCol = albedo * _ShadowTint.rgb;
                return lerp(shadowCol, albedo, lit) * light.color;
            }

            half4 frag (Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                CutawayClip(i.positionWS, i.positionCS);
                half3 n = normalize(i.normalWS);
                half3 albedo = _BaseColor.rgb * i.color.rgb;
                float4 shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                half3 col = ShadeLight(mainLight, albedo, n);

                // ambient (spherical harmonics) keeps caves readable
                col += albedo * SampleSH(n) * 0.55h;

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
                col += _RimColor.rgb * rim * (0.35h + 0.65h * mainLight.shadowAttenuation);

                // emission
                col += _EmissionColor.rgb;
                half em = i.color.a * _VertexEmission;
                if (_OreFlecks > 0.5h)
                {
                    // ore veins: a soft base glow plus twinkling flecks, so an exposed vein reads as
                    // glittering rock instead of one flat glowing slab
                    float3 cell = floor(i.positionWS * 2.2);
                    half hsh = frac(sin(dot(cell, float3(12.9898, 78.233, 37.719))) * 43758.5453);
                    half fleck = smoothstep(0.68h, 0.95h, hsh);
                    half tw = 0.55h + 0.45h * sin(_Time.y * 2.6 + hsh * 40.0);
                    em *= 0.3h + fleck * tw * 1.7h;
                }
                col += albedo * em;

                col = MixFog(col, i.fog);
                return half4(col, _Alpha * _BaseColor.a);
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

            struct A { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct V { float4 positionCS : SV_POSITION; };

            V ShadowVert (A v)
            {
                V o;
                float3 posWS = TransformObjectToWorld(v.positionOS.xyz);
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
            struct A { float4 positionOS : POSITION; };
            struct V { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; };
            V DVert (A v) { V o; o.positionWS = TransformObjectToWorld(v.positionOS.xyz); o.positionCS = TransformWorldToHClip(o.positionWS); return o; }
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
            struct A { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct V { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; float3 positionWS : TEXCOORD1; };
            V NVert (A v) { V o; o.positionWS = TransformObjectToWorld(v.positionOS.xyz); o.positionCS = TransformWorldToHClip(o.positionWS); o.normalWS = TransformObjectToWorldNormal(v.normalOS); return o; }
            half4 NFrag (V i) : SV_Target { CutawayClip(i.positionWS, i.positionCS); return half4(NormalizeNormalPerPixel(i.normalWS), 0); }
            ENDHLSL
        }
    }
    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
