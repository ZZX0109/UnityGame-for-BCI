Shader "Neuralife/Orbit" {
 SubShader {
  Tags { "RenderType"="Opaque" }
  Pass {
   Tags { "LightMode"="ForwardBase" }
   CGPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #pragma multi_compile_instancing
   #include "UnityCG.cginc"
   #include "Lighting.cginc"
   struct App { float4 p:POSITION; half3 n:NORMAL; fixed4 paint:COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
   struct Vary { float4 clip:SV_POSITION; half3 n:TEXCOORD0; half3 eye:TEXCOORD1; fixed4 paint:COLOR; UNITY_VERTEX_OUTPUT_STEREO };
   Vary vert(App v) {
    Vary o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_OUTPUT(Vary,o); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
    o.clip=UnityObjectToClipPos(v.p); o.n=UnityObjectToWorldNormal(v.n);
    o.eye=normalize(WorldSpaceViewDir(v.p)); o.paint=v.paint;
    #ifndef UNITY_COLORSPACE_GAMMA
    o.paint.rgb=GammaToLinearSpace(o.paint.rgb);
    #endif
    return o;
   }
   fixed4 frag(Vary i):SV_Target {
    half3 n=normalize(i.n), eye=normalize(i.eye), light=normalize(_WorldSpaceLightPos0.xyz);
    half lambert=saturate(dot(n,light)); half rim=1-saturate(dot(n,eye));
    half3 fill=lerp(half3(.23,.25,.29),half3(.74,.81,.89),n.y*.5+.5);
    half3 lit=i.paint.rgb*(fill+.48*lambert*_LightColor0.rgb);
    half h=saturate(dot(normalize(light+eye),n)); h*=h; h*=h; h*=h; h*=h;
    return fixed4(lit + i.paint.a*(.45*h+rim*rim*.28)*half3(.85,.94,1),1);
   }
   ENDCG
  }
 }
}
