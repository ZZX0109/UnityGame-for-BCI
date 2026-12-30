Shader "Neuralife/B Wear Studio"
{
    Properties {
        _Color ("Tint", Color) = (1,1,1,1)
        _Metallic ("Metal", Range(0,1)) = 0
        _Glossiness ("Finish", Range(0,1)) = .2
        _Dermis ("Hand finish",Range(0,1)) = 0
        _Skin ("Skin", 2D) = "white" {}
        _Arm ("Arm", 2D) = "white" {}
        _Forearm ("Wrist blend", Range(0,1)) = 0
    }
    SubShader {
        Tags { "RenderType"="Opaque" }
        Pass {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            struct app {
                float4 vertex:POSITION;
                float3 normal:NORMAL;
                float2 uv:TEXCOORD0;
                float2 uv2:TEXCOORD1;
                float4 detail:TEXCOORD2;
                float4 color:COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct v2f {
                float4 pos:SV_POSITION;
                float3 normal:TEXCOORD0;
                float4 uv:TEXCOORD1;
                float4 tint:COLOR;
                float4 detail:TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            sampler2D _Skin, _Arm;
            half _Metallic, _Glossiness, _Forearm, _Dermis;
            half4 _Color;
            v2f vert(app v) {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f,o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos=UnityObjectToClipPos(v.vertex);
                o.normal=mul((float3x3)UNITY_MATRIX_IT_MV,v.normal);
                o.uv=float4(v.uv,v.uv2);
                o.tint=v.color;
                o.detail=v.detail;
                return o;
            }
            half4 frag(v2f p):SV_Target {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(p);
                half3 n=normalize(p.normal);
                half3 albedo=tex2D(_Skin,p.uv.xy).rgb;
                if(_Forearm>.5) {
                    half3 tone=p.tint.rgb;
                    #ifndef UNITY_COLORSPACE_GAMMA
                    tone=GammaToLinearSpace(tone);
                    #endif
                    half3 wrist=lerp(tone,albedo,step(.999,p.tint.a));
                    albedo=lerp(tex2D(_Arm,p.uv.zw).rgb,wrist,saturate(p.tint.a/.99));
                }
                half3 L=normalize(half3(-.42,.78,.62));
                half3 key=saturate(dot(n,L)) * half3(.73,.71,.69);
                half3 fill=saturate(dot(n,normalize(half3(.7,.1,-.3)))) * half3(.18,.23,.30);
                half spec=pow(saturate(dot(n,normalize(L+half3(0,0,1)))),12+_Glossiness*60);
                half rim=pow(1-saturate(n.z),3);
                half3 rgb=_Color.rgb*albedo*(half3(.30,.315,.35)+key+fill)
                    + spec*(.055+.65*_Metallic) + rim*half3(.055,.085,.125);
                if(_Dermis>.5) {
                    // Rest-space grain follows the finger, with pixel-footprint filtering.
                    float3 mm=p.detail.xyz;
                    float detailFade=1-smoothstep(.10,1.55,length(fwidth(mm)));
                    float grain=sin(dot(mm,float3(13.71,17.22,8.9)))*sin(dot(mm,float3(10.1,6.8,13.17)));
                    half fold=saturate(p.detail.w);
                    half warm=saturate(.5-dot(n,L)*.42);
                    half3 diffuse=half3(.43,.385,.36)+key*.82+fill*.85;
                    half3 scatter=half3(.085,.022,.014)*warm*(.46+fold);
                    half3 tint=lerp(half3(1,1,1),half3(.93,.81,.78),fold);
                    half highlight=pow(saturate(dot(n,normalize(L+half3(0,0,1)))),27);
                    rgb=_Color.rgb*albedo*tint*(diffuse+scatter)*(1+grain*detailFade*.047)
                        +highlight*.046+rim*half3(.03,.04,.055);
                }
                return half4(rgb,1);
            }
            ENDCG
        }
    }
}
