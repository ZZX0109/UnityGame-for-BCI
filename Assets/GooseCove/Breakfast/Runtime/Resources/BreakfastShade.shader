Shader "Neuralife/GooseCove/Contact shade"
{
    Properties { _Color ("Tint",Color) = (0.32,0.13,0.055,0.42) }
    SubShader {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Pass {
            ZWrite Off
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            fixed4 _Color;
            struct v2f { float4 pos: SV_POSITION; float2 uv: TEXCOORD0; };
            v2f vert(appdata_base v) {
                v2f o;
                o.pos=UnityObjectToClipPos(v.vertex);
                o.uv=v.texcoord.xy*2-1;
                return o;
            }
            fixed4 frag(v2f i): SV_Target {
                float d=dot(i.uv, i.uv);
                return fixed4(_Color.rgb,_Color.a*saturate(1-d)*saturate(1-d));
            }
            ENDCG
        }
    }
}
