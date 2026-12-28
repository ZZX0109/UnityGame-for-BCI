Shader "Neuralife/E50Contact" {
 SubShader {
  Tags { "Queue"="Transparent-10" "RenderType"="Transparent" }
  Pass {
   ZWrite Off
   Blend SrcAlpha OneMinusSrcAlpha
   CGPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #pragma multi_compile_instancing
   #include "UnityCG.cginc"
   struct In { float4 vertex:POSITION; half4 col:COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
   struct Out { float4 pos:SV_POSITION; half4 col:COLOR; UNITY_VERTEX_OUTPUT_STEREO };
   Out vert(In v) {
     Out o;
     UNITY_SETUP_INSTANCE_ID(v);
     UNITY_INITIALIZE_OUTPUT(Out,o);
     UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
     o.pos=UnityObjectToClipPos(v.vertex); o.col=v.col;
     return o;
   }
   half4 frag(Out o):SV_Target { return o.col; }
   ENDCG
  }
 }
}
