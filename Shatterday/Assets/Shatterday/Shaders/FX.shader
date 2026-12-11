// Unlit effect shader for particles, streaks and flashes. Vertex colour (sRGB) × texture × tint.
// _SrcBlend/_DstBlend pick alpha-blended (dust) or additive (glow) on the material.
Shader "Shatterday/FX"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Tint ("Tint", Color) = (1,1,1,1)
        _Boost ("HDR Boost", Float) = 1
        _SkyDepth ("Sky object: drawn on the far plane (the sun)", Float) = 0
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
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _Tint;
                half _Boost;
                float _SkyDepth;
            CBUFFER_END

            // A sky object (the sun) is drawn on the far plane, whatever its size: the sneeze's 6 km fan of rays
            // reached past the 3 km far plane wherever the lens tilted off the sun and was cut along a straight line
            // (eval19 14_sneeze_active). Rock and the planet still hide it; anything behind the lens is still clipped.
            float4 SkyDepth(float4 cs)
            {
                if (_SkyDepth < 0.5) return cs;
                #if UNITY_REVERSED_Z
                    cs.z = cs.w * 1e-5;
                #else
                    cs.z = cs.w * (1.0 - 1e-5);
                #endif
                return cs;
            }

            struct Attributes { float4 positionOS : POSITION; half4 color : COLOR; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; half4 color : COLOR; float2 uv : TEXCOORD0; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.positionCS = SkyDepth(o.positionCS);
                #if defined(UNITY_COLORSPACE_GAMMA)
                o.color = v.color;
                #else
                o.color = half4(SRGBToLinear(v.color.rgb), v.color.a);
                #endif
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half4 t = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                half4 c = t * i.color * _Tint;
                c.rgb *= _Boost;
                return c;
            }
            ENDHLSL
        }
    }
}
