Shader "Neuralife/LL01 H02 Surface"
{
    Properties
    {
        _Color ("Base tint", Color) = (1,1,1,1)
        _MainTex ("Base color", 2D) = "white" {}
        [Normal] _BumpMap ("Tangent normals", 2D) = "bump" {}
        _BumpScale ("Normal strength", Range(0,2)) = 1
        _RoughnessMap ("Linear roughness", 2D) = "white" {}
        _Roughness ("Roughness scale", Range(0,1.5)) = 0.55
        _OcclusionMap ("Linear ambient occlusion", 2D) = "white" {}
        _OcclusionStrength ("Occlusion strength", Range(0,1)) = 1
        _Scatter ("Thin skin rim approximation", Range(0,0.2)) = 0
        _HairSpecular ("Hair highlight scale", Range(0,1)) = 1
        _OpacityMap ("Opacity mask", 2D) = "white" {}
        _Cutoff ("Hair cutout", Range(0,1)) = 0.45
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Culling", Float) = 2
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        LOD 300
        Cull [_Cull]
        CGPROGRAM
        #pragma target 3.0
        #pragma surface surf StandardSpecular addshadow fullforwardshadows
        #pragma shader_feature_local _ H02_CUTOUT
        #pragma shader_feature_local _ H02_NORMAL
        #pragma shader_feature_local _ H02_ROUGHNESS
        #pragma shader_feature_local _ H02_AO

        sampler2D _MainTex, _BumpMap, _RoughnessMap, _OcclusionMap, _OpacityMap;
        half _Roughness, _BumpScale, _OcclusionStrength, _Scatter, _HairSpecular, _Cutoff;
        fixed4 _Color;
        struct Input { float2 uv_MainTex; half3 viewDir; };

        void surf(Input i, inout SurfaceOutputStandardSpecular o)
        {
            fixed4 tint=tex2D(_MainTex,i.uv_MainTex)*_Color;
            #ifdef H02_CUTOUT
            clip(tint.a*tex2D(_OpacityMap,i.uv_MainTex).r-_Cutoff);
            #endif
            o.Albedo=tint.rgb;
            o.Normal=half3(0,0,1);
            #ifdef H02_NORMAL
            o.Normal=UnpackScaleNormal(tex2D(_BumpMap,i.uv_MainTex),_BumpScale);
            #endif
            half rough=_Roughness;
            #ifdef H02_ROUGHNESS
            rough*=tex2D(_RoughnessMap,i.uv_MainTex).r;
            #endif
            // The skin maps retain local eye/cheek/elbow variation. Lift the
            // low end smoothly so small wet-looking highlights do not clip.
            half skin=step(0.0001h,_Scatter);
            rough=lerp(rough,0.36h+0.63h*rough,skin);
            o.Smoothness=1-clamp(rough,0.055h,0.97h);
            o.Specular=unity_ColorSpaceDielectricSpec.rgb*lerp(1.0h,0.45h,skin)*_HairSpecular;
            o.Occlusion=1;
            #ifdef H02_AO
            o.Occlusion=lerp(1,tex2D(_OcclusionMap,i.uv_MainTex).r,_OcclusionStrength);
            #endif
            half rim=1-saturate(dot(normalize(i.viewDir),o.Normal));
            o.Emission=tint.rgb*half3(1,.42h,.25h)*(_Scatter*rim*rim);
            o.Alpha=1;
        }
        ENDCG
    }
    FallBack "Standard"
}
