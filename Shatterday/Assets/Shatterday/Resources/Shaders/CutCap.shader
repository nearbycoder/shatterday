// The section cap (pass 100, see Shaders/CutCap.hlsl): one quad laid on the tunnel cut-away's plane, across the whole
// frame, drawn after the opaque geometry where the terrain's stencil count says the plane is inside rock. It writes the
// plane's depth, so nothing beyond the cut face (the far crust, buried stones, crystal roots, the pad from below) shows
// through it. Outside a cut, or for any camera but the one that cuts, the quad collapses to nothing.
Shader "Shatterday/CutCap"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry+450" }

        Pass
        {
            Name "CutCap"
            Tags { "LightMode"="UniversalForward" }
            Cull Off
            ZWrite On
            ZTest LEqual
            Stencil { Ref 1 ReadMask 1 Comp Equal Pass Keep }

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareNormalsTexture.hlsl"

            // (Toon.shader's globals the cap reads)
            float4 _CutCam;
            float4 _CutPip;
            float4 _GrumbleCenter;
            float4 _PipLamp;
            half4 _PipLampCol;
            #define CUTCAP_LOOK
            #include "Assets/Shatterday/Shaders/DeepLight.hlsl"
            #include "Assets/Shatterday/Shaders/CutCap.hlsl"

            struct A { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct V { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; };

            V vert (A v)
            {
                V o = (V)0;
                // only for the lens that cuts (the globals carry its position), and only while the cap is live
                bool live = CutCapLive() && distance(_WorldSpaceCameraPos, _CutCam.xyz) < 0.05;
                if (!live) { o.positionCS = float4(0, 0, 0, 1); return o; }
                // a corner of the frame, a little past it, pushed out along its view ray onto the section
                float2 ndc = v.uv * 2.0 - 1.0;
                ndc *= 1.04;
                float3 right = UNITY_MATRIX_V[0].xyz, up = UNITY_MATRIX_V[1].xyz, fwd = -UNITY_MATRIX_V[2].xyz;
                float3 d = fwd + right * (ndc.x / UNITY_MATRIX_P._m00) + up * (ndc.y / UNITY_MATRIX_P._m11);
                float3 ax = CutAxis();
                float s = (CutDist() - dot(_WorldSpaceCameraPos - _CutCam.xyz, ax)) / max(dot(d, ax), 0.05);
                float3 p = _WorldSpaceCameraPos + d * s;
                o.positionWS = p;
                o.positionCS = TransformWorldToHClip(p);
                return o;
            }

            half4 frag (V i) : SV_Target
            {
                half3 col = CutCapColor(i.positionWS);
                // The ink line round the cap, on the cap's side: where the first surface past the plane (the scene's depth
                // from the prepass, which the cut clips too) lies within a couple of pixels' worth of depth behind it,
                // the rock's edge meets the plane right here. (The terrain's own line is on the cave side, where the
                // rock is dark already and a dark line didn't show.) Only where the depth and normals textures are ready
                // before the opaque pass (SSAO's DepthNormals prepass), and not where something stands in front of the
                // cap. The surface must face away from the lens: the rock's own wall, seen from inside the rock. A gem or
                // stone buried behind the plane shows its front faces there, and inked its outline onto the cap as a
                // dotted line.
                if (_CutCapRef.z > 0.5)
                {
                    float2 uv = GetNormalizedScreenSpaceUV(i.positionCS);
                    float sceneEye = LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams);
                    float capEye = LinearEyeDepth(i.positionCS.z, _ZBufferParams);
                    float gap = sceneEye - capEye;
                    float fw = max(fwidth(gap), 1e-4);
                    half ink = (half)(1.0 - saturate(max(gap, 0.0) / (fw * 2.6))) * (half)(1.0 - smoothstep(0.25, 0.5, gap))
                             * (half)step(-0.02, gap);
                    if (ink > 0.001h)
                    {
                        float facing = dot(SampleSceneNormals(uv), normalize(_WorldSpaceCameraPos - i.positionWS));
                        ink *= (half)smoothstep(0.12, -0.08, facing);
                    }
                    col = lerp(col, half3(0.03h, 0.022h, 0.04h), ink * 0.9h);
                }
                if (CutCapDebug()) return half4(1.0h, 0.0h, 1.0h, 1.0h);   // debug: the cap in magenta
                return half4(col, 1.0h);
            }
            ENDHLSL
        }
    }
}
