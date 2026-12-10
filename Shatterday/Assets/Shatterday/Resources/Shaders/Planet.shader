// Hollyhock, the garden planet in the sky (URP 17 / Unity 6).
// The mesh carries the planet's height, bloom and ice fields per corner in UV0 (SceneDressing.PlanetMesh); this
// shader thresholds them per pixel, so seas, coasts, flower fields and ice caps are crisp vector shapes that cut
// across the facets. (One flat colour per facet read as "a blocky, pixelated continent texture", eval16/eval17.)
// Lit like the Toon shader: banded half-lambert sun, cool shadow tint, a blue rim, a faint glow on the night side.
Shader "Shatterday/Planet"
{
    Properties
    {
        _ShadowTint ("Shadow Tint", Color) = (0.36,0.38,0.66,1)
        _RimColor ("Rim Color", Color) = (0.62,0.86,1,1)
        _RimPower ("Rim Power", Range(0.5,8)) = 2.2
        _RimStrength ("Rim Strength", Range(0,1)) = 0.8
        _Bands ("Light Bands", Range(1,6)) = 3
        _Glow ("Night-side glow", Range(0,1)) = 0.11
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ShadowTint;
                half4 _RimColor;
                half _RimPower;
                half _RimStrength;
                half _Bands;
                half _Glow;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; float4 field : TEXCOORD2; };

            Varyings vert (Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.field = v.uv;
                return o;
            }

            // 1 above the edge, 0 below, anti-aliased over about a pixel
            half Above(float x, float edge)
            {
                float w = max(fwidth(x), 1e-4) * 0.75;
                return (half)smoothstep(edge - w, edge + w, x);
            }

            half3 Lin(half3 srgb) { return SRGBToLinear(srgb); }

            half4 frag (Varyings i) : SV_Target
            {
                // field: x = height, y = flower bloom, z = latitude (|y|), w = unused
                float h = i.field.x, bloom = i.field.y, lat = i.field.z;
                half3 col = Lin(half3(0.25h, 0.55h, 0.78h));                                         // deep sea
                col = lerp(col, Lin(half3(0.38h, 0.74h, 0.82h)), Above(h, 0.44));                    // shallows
                col = lerp(col, Lin(half3(0.98h, 0.88h, 0.62h)), Above(h, 0.52));                    // beaches
                half land = Above(h, 0.545);
                half3 ground = lerp(Lin(half3(0.48h, 0.8h, 0.44h)), Lin(half3(0.7h, 0.88h, 0.48h)), Above(h, 0.66));   // gardens, high meadows
                ground = lerp(ground, Lin(half3(0.97h, 0.68h, 0.78h)), Above(bloom, 0.6));         // flower fields
                col = lerp(col, ground, land);
                col = lerp(col, Lin(half3(0.95h, 0.97h, 1.0h)), Above(lat, 0.88 - (h - 0.5) * 0.2)); // ice caps

                half3 n = normalize(i.normalWS);
                Light light = GetMainLight();
                half ndl = dot(n, light.direction) * 0.5h + 0.5h;
                half b = max(1.0h, _Bands);
                half bx = saturate(ndl) * b;
                half fl = floor(bx);
                half lit = (fl + smoothstep(0.2h, 0.8h, bx - fl)) / b;     // soft band edges: the facets are flat-shaded
                half3 shadowCol = col * lerp((half3)Luminance(_ShadowTint.rgb), _ShadowTint.rgb, 0.55h);
                half3 c = lerp(shadowCol, col, lit) * light.color;
                c += col * SampleSH(n) * 0.42h;
                half3 v = normalize(GetWorldSpaceViewDir(i.positionWS));
                c += _RimColor.rgb * pow(1.0h - saturate(dot(n, v)), _RimPower) * _RimStrength;
                c += col * _Glow;
                return half4(c, 1);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
