// Draws a video clip in its true colours. On desktop Unity turns a decoded picture into linear light with a cubic that is up to
// 4 levels too dark in the shadows (GammaToLinearSpace in UnityCG.cginc); this undoes the cubic and applies the exact curve.
Shader "Custom/CutScenes/ClipOverlay" {
    Properties { _MainTex ("Clip", 2D) = "white" {} }
    SubShader {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Cull Off ZWrite Off ZTest [unity_GUIZTestMode] Blend SrcAlpha OneMinusSrcAlpha
        Pass {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; };
            v2f vert(appdata_full v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord.xy; o.color = v.color; return o; }
            float4 frag(v2f i) : SV_Target {
                float3 x = saturate(tex2D(_MainTex, i.uv).rgb);
                float3 s = max(1.055 * pow(max(x, 1e-6), 1 / 2.4) - 0.055, 0.001);
                for (int n = 0; n < 3; n++)   // Newton: solve cubic(s) = x
                    s = max(s - (s * (s * (s * 0.305306011 + 0.682171111) + 0.012522878) - x) / (s * (s * 0.915918033 + 1.364342222) + 0.012522878), 0);
                s = min(s * 1.007, 1);        // its video conversion multiplies brightness by 1.156 where 255/219 is meant: white came out as 253
                float3 exact = s <= 0.04045 ? s / 12.92 : pow((s + 0.055) / 1.055, 2.4);
                return float4(exact, 1) * i.color;
            }
            ENDHLSL
        }
    }
}
