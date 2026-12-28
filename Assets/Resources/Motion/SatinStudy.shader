Shader "Neuralife/SatinStudy"
{
 Properties { _Color ("Albedo",Color)=(1,1,1,1) }
 SubShader {
 Tags { "RenderType"="Opaque" "Queue"="Geometry" }
 Pass {
 CGPROGRAM
 #pragma vertex vert
 #pragma fragment frag
 #pragma multi_compile_instancing
 #include "UnityCG.cginc"
 struct mesh { float4 vertex:POSITION; float3 normal:NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
 struct screen { float4 pos:SV_POSITION; float3 normal:TEXCOORD0; float3 eye:TEXCOORD1; UNITY_VERTEX_OUTPUT_STEREO };
 screen vert(mesh input){
    screen o; UNITY_SETUP_INSTANCE_ID(input); UNITY_INITIALIZE_OUTPUT(screen,o); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
    o.pos=UnityObjectToClipPos(input.vertex);
    o.normal=UnityObjectToWorldNormal(input.normal);
    o.eye=UnityWorldSpaceViewDir(mul(unity_ObjectToWorld,input.vertex).xyz);
    return o;
 }
 float4 _Color;
 half4 frag(screen i):SV_Target{
    float3 n=normalize(i.normal), v=normalize(i.eye);
    float3 light=normalize(float3(.56,.86,.58));
    float key=saturate(dot(n,light)*.56+.44);
    float sky=n.y*.5+.5;
    float wrap=saturate(dot(n,normalize(float3(-.82,.30,-.46))));
    float rim=pow(1-saturate(dot(n,v)),3);
    float3 value=float3(.32,.39,.47)+sky*.21+key*float3(.48,.44,.39)+pow(wrap,3)*float3(.19,.24,.28);
    float shine=.045*pow(saturate(dot(n,normalize(light+v))),28)+rim*.11;
    #ifndef UNITY_COLORSPACE_GAMMA
    value=GammaToLinearSpace(value);
    #endif
    return half4(_Color.rgb*value+shine,1);
 }
 ENDCG
 }
 }
 Fallback "Diffuse"
}
