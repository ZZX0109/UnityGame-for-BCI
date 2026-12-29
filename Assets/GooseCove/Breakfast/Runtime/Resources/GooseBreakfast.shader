Shader "Neuralife/GooseCove/Breakfast"
{
    Properties
    {
        _Color ("Tint", Color) = (1,1,1,1)
        _MainTex ("Surface", 2D) = "white" {}
        _Gloss ("Highlight", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fwdbase nolightmap nodirlightmap nodynlightmap novertexlight
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            #include "AutoLight.cginc"
            sampler2D _MainTex;
            float4 _MainTex_ST;
            half4 _Color;
            half _Gloss;
            struct InputVertex
            {
                float4 vertex : POSITION;
                half3 normal : NORMAL;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Pixel
            {
                float4 pos : SV_POSITION;
                half4 color : COLOR;
                half3 normal : TEXCOORD0;
                float3 world : TEXCOORD1;
                float2 uv : TEXCOORD2;
                SHADOW_COORDS(3)
                UNITY_VERTEX_OUTPUT_STEREO
            };
            Pixel vert(InputVertex v)
            {
                Pixel o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(Pixel, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.color = v.color * _Color;
                TRANSFER_SHADOW(o);
                return o;
            }
            half4 frag(Pixel i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half3 n = normalize(i.normal);
                half3 light = normalize(_WorldSpaceLightPos0.xyz + half3(0,0.001,0));
                half3 view = normalize(lerp(UnityWorldSpaceViewDir(i.world),
                                            UNITY_MATRIX_V[2].xyz, unity_OrthoParams.w));
                half direct = smoothstep(-0.24, 0.96, dot(n,light)) * SHADOW_ATTENUATION(i);
                // Soft bounce from the wooden tabletop. Keep the printed colours readable in shadow.
                half3 bounce = lerp(half3(.66,.50,.47), half3(.84,.82,.82), saturate(.55 + .45*n.y));
                half3 shade = lerp(bounce, half3(1.06,1.035,1), direct);
                half sheen = pow(saturate(dot(n,normalize(light+view))), 36) * direct;
                sheen += 0.28 * pow(1-saturate(dot(n,view)), 3);
                #ifndef UNITY_COLORSPACE_GAMMA
                shade *= shade;
                #endif
                return half4(tex2D(_MainTex, i.uv).rgb * i.color.rgb * shade + _Gloss * i.color.a * sheen, 1);
            }
            ENDCG
        }
        UsePass "Legacy Shaders/VertexLit/SHADOWCASTER"
    }
    Fallback "Diffuse"
}
