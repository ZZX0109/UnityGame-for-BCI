Shader "Neuralife/R24 Surface Labels"
{
    Properties
    {
        _MainTex ("Font Atlas", 2D) = "white" {}
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Cull Off
        ZWrite Off
        ZTest LEqual
        // The glyph plane shares the keycap surface. Bias only enough to avoid z-fighting.
        Offset -1, -1
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"

            struct Vertex
            {
                float4 position : POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
            };

            struct Interpolator
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
            };

            sampler2D _MainTex;

            Interpolator Vert(Vertex input)
            {
                Interpolator output;
                output.position = UnityObjectToClipPos(input.position);
                output.uv = input.uv;
                output.color = input.color;
                return output;
            }

            fixed4 Frag(Interpolator input) : SV_Target
            {
                fixed opacity = tex2D(_MainTex, input.uv).a * input.color.a;
                return fixed4(input.color.rgb, opacity);
            }
            ENDCG
        }
    }
}
