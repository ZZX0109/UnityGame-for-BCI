Shader "Neuralife/Elena Forearm Skin"
{
    Properties
    {
        _ElenaColor ("Elena skin", 2D) = "white" {}
        _DonorColor ("Avatar skin", 2D) = "white" {}
        _ElenaRoughnessMap ("Elena roughness", 2D) = "white" {}
        _ElenaRoughnessFactor ("Elena roughness multiplier", Range(0,1)) = .9
        _DonorSmoothness ("Avatar skin smoothness", Range(0,1)) = .15
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        LOD 200

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows addshadow
        #pragma target 3.0
        #include "UnityCG.cginc"

        sampler2D _ElenaRoughnessMap;
        sampler2D _ElenaColor;
        sampler2D _DonorColor;
        half _ElenaRoughnessFactor;
        half _DonorSmoothness;
        struct Input
        {
            float2 uv_ElenaRoughnessMap;
            float2 uv_ElenaColor;
            float2 uv2_DonorColor;
            fixed4 skin : COLOR;
        };

        void surf(Input IN, inout SurfaceOutputStandard surface)
        {
            half nativePalm = step(.999h,IN.skin.a);
            half nativeTone = saturate(IN.skin.a / .99h);
            half3 tone = IN.skin.rgb;
            #ifndef UNITY_COLORSPACE_GAMMA
            tone = GammaToLinearSpace(tone);
            #endif
            half3 wrist = lerp(tone,tex2D(_ElenaColor,IN.uv_ElenaColor).rgb,nativePalm);
            surface.Albedo = lerp(tex2D(_DonorColor,IN.uv2_DonorColor).rgb,
                wrist,nativeTone);
            surface.Metallic = 0;
            half elenaRoughness = tex2D(_ElenaRoughnessMap,IN.uv_ElenaRoughnessMap).g * _ElenaRoughnessFactor;
            surface.Smoothness = lerp(_DonorSmoothness,
                lerp(.38h,1-saturate(elenaRoughness),nativePalm),nativeTone);
            surface.Alpha = 1;
        }
        ENDCG
    }
    Fallback "Standard"
}
