Shader "Custom/TextureWithZeroClip"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        // A cutscene fade: how far the picture has gone over into the next one, and into one colour (its alpha)
        _NextTex ("Next texture", 2D) = "black" {}
        _NextShare ("Share of the next texture", Float) = 0
        _Flat ("Colour to fade to", Vector) = (0, 0, 0, 0)
        // SrcAlpha for a picture; One for the direct buffer, whose colours already carry their alpha
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Source blend", Float) = 5
        // OneMinusSrcAlpha, One, OneMinusSrcAlpha. A picture loop goes only where its picture still shows, by the target's alpha
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Target blend", Float) = 10
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlendAlpha ("Source blend, alpha", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlendAlpha ("Target blend, alpha", Float) = 10
    }
    SubShader
    {
        Tags
        {
            "RenderType"="Opaque"
        }

        Pass
        {
            Blend [_SrcBlend] [_DstBlend], [_SrcBlendAlpha] [_DstBlendAlpha]

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float2 uv : TEXCOORD0;
                float4 vertex : SV_POSITION;
            };

            sampler2D _MainTex;
            float4 _MainTex_ST;
            sampler2D _NextTex;
            float _NextShare;
            float4 _Flat;

            v2f vert(appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float4 index = lerp(tex2D(_MainTex, i.uv), tex2D(_NextTex, i.uv), _NextShare);

                // Discard if index alpha is 0
                if (index.a < 0.01)
                    discard;

                index.rgb = lerp(index.rgb, _Flat.rgb * index.a, _Flat.a);
                return index;
            }
            ENDCG
        }
    }
}