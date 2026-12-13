// The Enhanced reach squares: the ground itself, lighter where it is dark and darker where it is bright, keeping
// its colour (owner, TASK-972 round 6; 2026-12-11: "darker colors on very light terrain like snow").
// Fixed-function blending, no screen copy, in three passes over the same square:
//   0. clamp:     d = min(d,1)   (an HDR target holds sunlit snow above 1, where the bend would go to black)
//   1. multiply:  d' = m*d       (Blend DstColor SrcColor: src*dst + dst*src, so the vertex colour carries m/2)
//   2. bend:      d'' = d'*(1 + _Bend - d')   (Blend DstColor OneMinusDstColor: src*dst + dst*(1-dst))
// so a dark ground comes out ~m*(1+_Bend) brighter and one past the crossover darker (ArenaBoardMarks sets both).
//
// Lives under Resources/ so Shader.Find resolves it in a player build without a material asset.
Shader "BakAgain/GroundLighten" {
    Properties {
        _Bend ("Bend", Float) = 0.4
    }
    SubShader {
        Tags { "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        float _Bend;

        struct Attributes {
            float4 positionOS : POSITION;
            half4 color : COLOR;
        };

        struct Varyings {
            float4 positionCS : SV_POSITION;
            half4 color : COLOR;
        };

        Varyings vert(Attributes input) {
            Varyings output;
            output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
            output.color = input.color;
            return output;
        }
        ENDHLSL

        // URP draws a renderer's SRPDefaultUnlit pass, then UniversalForward, then UniversalForwardOnly.
        Pass {
            Name "GroundClamp"
            Tags { "LightMode"="SRPDefaultUnlit" }
            BlendOp Min
            Blend One One
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            half4 frag(Varyings input) : SV_Target { return half4(1, 1, 1, 1); }
            ENDHLSL
        }

        Pass {
            Name "GroundMultiply"
            Tags { "LightMode"="UniversalForward" }
            Blend DstColor SrcColor
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            half4 frag(Varyings input) : SV_Target { return half4(input.color.rgb, 1); }
            ENDHLSL
        }

        Pass {
            Name "GroundBend"
            Tags { "LightMode"="UniversalForwardOnly" }
            Blend DstColor OneMinusDstColor
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            half4 frag(Varyings input) : SV_Target { return half4(_Bend.xxx, 1); }
            ENDHLSL
        }
    }
}
