Shader "Neuralife/PracticeReference"
{
    Properties { _Color ("Tint",Color) = (.1,.5,1,.32) }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            fixed4 _Color;
            struct V { float4 pos:SV_POSITION; float3 n:TEXCOORD0; float3 eye:TEXCOORD1; };
            V vert(appdata_base v)
            {
                V o;
                o.pos=UnityObjectToClipPos(v.vertex);
                o.n=UnityObjectToWorldNormal(v.normal);
                o.eye=UnityWorldSpaceViewDir(mul(unity_ObjectToWorld,v.vertex).xyz);
                return o;
            }
            fixed4 frag(V i):SV_Target
            {
                float rim=pow(1-saturate(dot(normalize(i.eye),normalize(i.n))),2);
                return fixed4(lerp(_Color.rgb,float3(.42,.87,1),rim),_Color.a+.6*rim);
            }
            ENDCG
        }
    }
}
