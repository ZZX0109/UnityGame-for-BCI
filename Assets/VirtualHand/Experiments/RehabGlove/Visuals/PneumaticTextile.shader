Shader "Neuralife/Pneumatic textile" {
 SubShader {
  Tags { "RenderType"="Opaque" "Queue"="Geometry" }
  Pass {
   Cull Back
   CGPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #pragma multi_compile_instancing
   #include "UnityCG.cginc"
   struct Input { float4 v:POSITION; float3 n:NORMAL; float2 uv:TEXCOORD0; float4 color:COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
   struct Vary { float4 p:SV_POSITION; float3 n:TEXCOORD0; float2 uv:TEXCOORD1; float4 color:COLOR; float3 view:TEXCOORD2; UNITY_VERTEX_OUTPUT_STEREO };
   float _View;
   float4 _Digit0,_Digit1,_Digit2,_Digit3,_Digit4;
   Vary vert(Input i) {
    Vary o; UNITY_SETUP_INSTANCE_ID(i); UNITY_INITIALIZE_OUTPUT(Vary,o); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
    o.p=UnityObjectToClipPos(i.v); o.n=UnityObjectToWorldNormal(i.n);
    o.uv=i.uv; o.view=WorldSpaceViewDir(i.v);
    float3 c=i.color.rgb; float z=i.color.a*7.96875;
    if(_View==1)c=lerp(c,float3(.06,.64,.95),.65);
    if(_View==2 && z>.5) {
     float4 d=z<1.5?_Digit0:z<2.5?_Digit1:z<3.5?_Digit2:z<4.5?_Digit3:_Digit4;
     float3 active=lerp(float3(.09,.82,.73),float3(1,.58,.13),d.x);
     if(d.w>.5)active=lerp(float3(.32,.72,1),float3(.59,.4,.97),d.x);
     if(d.z>.5)active=float3(.24,.96,.49);
     c=(d.y>.5?active:float3(.46,.49,.54))*(.6+.48*c.g);
    }
    #ifndef UNITY_COLORSPACE_GAMMA
     c=GammaToLinearSpace(c);
    #endif
    o.color=float4(c,i.color.r); return o;
   }
   half4 frag(Vary i):SV_Target {
    float3 n=normalize(i.n),v=normalize(i.view),l=normalize(float3(-.4,.8,-.32));
    float diffuse=.63+.32*saturate(dot(n,l))+.13*saturate(dot(n,v));
    float rim=pow(1-saturate(dot(n,v)),3);
    float sheen=pow(saturate(dot(n,normalize(v+l))),24);
    float2 weave=sin(i.uv*float2(4,5.5));
    float fabric=1+.12*weave.x*weave.y*saturate(1-length(fwidth(i.uv)))*step(i.color.a,.2);
    float2 q=i.uv/2.4;
    float aa=max(.015,length(fwidth(q))*.32);
    q.x+=floor(q.y)*.5;
    float bead=(1-smoothstep(.26-aa,.26+aa,length(frac(q)-.5)))*saturate(1-aa)*step(abs(i.color.a*255-32),.5);
    return half4(i.color.rgb*diffuse*fabric+.045*rim+sheen*.055+bead*(.098+.14*sheen),1);
   }
   ENDCG
  }
 }
}