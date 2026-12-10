Shader "Neuralife/In-Hand Pinch Ball"
{
    Properties
    {
        _BallColor ("Ball", Color) = (0.96, 0.48, 0.15, 1)
        _MarkColor ("Outline and cross", Color) = (0.09, 0.15, 0.23, 1)
        _FaceColor ("Cross background", Color) = (1, 0.92, 0.71, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            fixed4 _BallColor, _MarkColor, _FaceColor;

            struct VertexInput
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
            };

            struct FragmentInput
            {
                float4 vertex : SV_POSITION;
                float3 surfaceDirection : TEXCOORD0;
            };

            FragmentInput vert(VertexInput input)
            {
                FragmentInput output;
                output.vertex = UnityObjectToClipPos(input.vertex);
                output.surfaceDirection = input.normal;
                return output;
            }

            fixed4 frag(FragmentInput input) : SV_Target
            {
                float3 surface = normalize(input.surfaceDirection);
                // The mark is painted on the ball's local surface and moves with it.
                float3 front = normalize(float3(1.0, 0.10, 0.13));
                float3 right = normalize(cross(front, float3(0.0, 1.0, 0.0)));
                float3 up = cross(right, front);
                float2 facePosition = float2(dot(surface, right), dot(surface, up));
                float facing = dot(surface, front);
                float edge = max(fwidth(facing), 0.001);
                float rim = smoothstep(0.87 - edge, 0.87 + edge, facing);
                float face = smoothstep(0.895 - edge, 0.895 + edge, facing);
                float2 span = abs(facePosition);
                float crossWidth = min(span.x, span.y);
                float crossLength = max(span.x, span.y);
                float crossMark = (1.0 - smoothstep(0.026, 0.042, crossWidth)) *
                    (1.0 - smoothstep(0.17, 0.19, crossLength));

                fixed3 color = lerp(_BallColor.rgb, _MarkColor.rgb, rim);
                color = lerp(color, lerp(_FaceColor.rgb, _MarkColor.rgb, crossMark), face);
                float diffuse = saturate(dot(surface, normalize(float3(0.8, 0.57, -0.22))));
                return fixed4(color * (0.62 + 0.38 * diffuse), 1.0);
            }
            ENDCG
        }
    }
}
