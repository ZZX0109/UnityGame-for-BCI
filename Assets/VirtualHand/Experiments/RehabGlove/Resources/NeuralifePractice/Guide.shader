Shader "Neuralife/PracticeGuide"
{
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            ZWrite Off
            ZTest Always
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct varyings { float4 pos:SV_POSITION; float3 normal:TEXCOORD0; float3 dir:TEXCOORD1; };
            varyings vert(appdata_base v)
            {
                varyings o;
                o.pos=UnityObjectToClipPos(v.vertex);
                o.normal=UnityObjectToWorldNormal(v.normal);
                o.dir=UnityWorldSpaceViewDir(mul(unity_ObjectToWorld,v.vertex).xyz);
                return o;
            }
            fixed4 frag(varyings i):SV_Target
            {
                float edge=pow(1-abs(dot(normalize(i.dir),normalize(i.normal))),2);
                return fixed4(.18,.80,1,.08+.7*edge);
            }
            ENDCG
        }
    }
}
