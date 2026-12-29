Shader "Neuralife/E50Surface" {
 SubShader {
  Tags { "RenderType"="Opaque" "Queue"="Geometry" }
  Pass {
   Tags { "LightMode"="ForwardBase" }
   CGPROGRAM
   #pragma target 3.0
   #pragma vertex vert
   #pragma fragment frag
   #pragma multi_compile_instancing
   #pragma multi_compile_fwdbase nolightmap nodirlightmap nodynlightmap novertexlight
   #include "UnityCG.cginc"
   #include "Lighting.cginc"
   #include "AutoLight.cginc"
   struct App {
    float4 vertex:POSITION;
    float3 normal:NORMAL;
    float2 uv:TEXCOORD1;
    float4 color:COLOR;
    UNITY_VERTEX_INPUT_INSTANCE_ID
   };
   struct Vary {
    float4 pos:SV_POSITION;
    half3 n:TEXCOORD0;
    float3 eye:TEXCOORD1;
    float4 localAO:TEXCOORD2;
    half4 types:TEXCOORD3;
    half4 tint:COLOR;
    SHADOW_COORDS(4)
    UNITY_VERTEX_OUTPUT_STEREO
   };
   Vary vert(App v) {
    Vary o;
    UNITY_SETUP_INSTANCE_ID(v);
    UNITY_INITIALIZE_OUTPUT(Vary,o);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
    o.pos=UnityObjectToClipPos(v.vertex);
    o.n=UnityObjectToWorldNormal(v.normal);
    o.eye=WorldSpaceViewDir(v.vertex);
    // Local grain stays glued to the wheel, including in stereo.
    o.localAO=float4(v.vertex.xyz,v.uv.x);
    float t=floor(v.color.a*255+.5);
    o.types=half4(t==26 || t==20,t==18 || t==24,t>=128,t==83);
    o.tint=half4(GammaToLinearSpace(v.color.rgb),v.color.a);
    TRANSFER_SHADOW(o);
    return o;
   }
   half4 frag(Vary i):SV_Target {
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
    half3 N=normalize(i.n),V=normalize(i.eye),L=normalize(_WorldSpaceLightPos0.xyz);
    half cloth=i.types.x, rubber=i.types.y, metal=i.types.z, led=i.types.w;
    half isPaint=step(.34h,i.tint.a)*(1-metal);
    half rough=.50h+.31h*cloth+.18h*rubber-.20h*metal-.14h*isPaint-.22h*led;
    half ao=1.0h-.78h*saturate(i.localAO.w);
    float3 p=i.localAO.xyz;
    // Cross-woven yarns. Suppress frequencies above the pixel footprint.
    float2 uv=float2(p.x,p.z+p.y)*float2(472,512);
    float2 fade=saturate(1.0-1.8*fwidth(uv));
    float2 weave=cos(6.283185*uv)*fade;
    half grain=1+.125h*cloth*(weave.x+weave.y-.45h*weave.x*weave.y);
    half3 baseCol=i.tint.rgb*grain;
    half3 H=normalize(V+L);
    half nv=saturate(dot(N,V)), nl=saturate(dot(N,L)), nh=saturate(dot(N,H));
    half a2=rough*rough*rough*rough;
    half den=nh*nh*(a2-1)+1;
    half D=a2/(3.14159h*den*den+.00007h);
    half k=(rough+1)*(rough+1)*.125h;
    half G=.25h/((nv*(1-k)+k)*(nl*(1-k)+k)+.0002h);
    half3 f0=lerp(half3(.026,.026,.026),baseCol,metal*.84h);
    half F=pow(1-saturate(dot(H,V)),5);
    half3 spec=(f0+(1-f0)*F)*D*G;
    half3 ambient=lerp(half3(.17,.16,.155),half3(.76,.78,.81),N.y*.5h+.5h);
    half3 R=reflect(-V,N);
    // Broad reflected light panels give the powder-coated and machined parts
    // distinct highlights even in rooms without a baked reflection probe.
    half strip=pow(saturate(dot(R,half3(-.778,.512,.36))),18);
    half soft=pow(saturate(dot(R,half3(.318,.856,-.406))),6);
    half edge=pow(1-nv,4);
    half3 bounce=(.04h+.25h*soft+.54h*strip+.13h*edge)*(1-rough)*(f0+.075h*edge);
    half sh=SHADOW_ATTENUATION(i);
    half3 diffuse=baseCol*(1-.72h*metal);
    half3 result=ambient*ao*diffuse+ao*bounce;
    result+=(diffuse+spec)*_LightColor0.rgb*(sh*nl)*lerp(ao,1,.42h);
    // Broad, low contrast highlights on dark parts. Keep these in linear
    // space and use the per-eye view, with no screen-space edge filter.
    half grazing=(1-nv)*(1-nv);
    half sky=saturate(.50h+.50h*N.y);
    half sheen=cloth*(.009h+.041h*grazing)*(.28h+.72h*sky);
    half tyre=rubber*(.003h+.014h*grazing+.013h*soft)*(.45h+.55h*sky);
    half polymer=(1-metal)*(1-rubber)*(1-cloth)*(1-isPaint)*(1-led);
    half trim=polymer*(.003h+.013h*soft+.018h*edge);
    result+=ao*(sheen+tyre+trim)*half3(.92h,.965h,1.0h)+baseCol*.48h*led;
    #ifdef UNITY_COLORSPACE_GAMMA
    result=LinearToGammaSpace(result);
    #endif
    return half4(result,1);
   }
   ENDCG
  }
  UsePass "Legacy Shaders/VertexLit/SHADOWCASTER"
 }
}
