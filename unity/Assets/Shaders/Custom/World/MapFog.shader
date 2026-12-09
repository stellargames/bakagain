// The above-ground fog of war on the overhead map (TASK-873, spec 2026-10-15-enhanced-map-notes-and-fog-design):
// a quad over the zone whose texture holds one texel per movement cell, 1 where still unseen. Bilinear
// filtering softens the edge. Drawn over the whole world (ZTest Always) in the map's fill colour; the party
// marker and the note pins are UI above it.
Shader "BakAgain/MapFog" {
    Properties {
        _MainTex ("Fog mask (alpha)", 2D) = "black" {}
        _Color ("Fill colour", Color) = (0, 0, 0, 1)
    }
    SubShader {
        Tags { "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+100" "IgnoreProjector"="True" }
        Pass {
            Name "MapFog"
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };

            Varyings vert(Attributes input) {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                return output;
            }

            half4 frag(Varyings input) : SV_Target {
                half fog = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv).a;
                return half4(_Color.rgb, fog * _Color.a);
            }
            ENDHLSL
        }
    }
}
