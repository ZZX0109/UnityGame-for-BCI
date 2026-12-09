Shader "Neuralife/Upper Limb Review Skin"
{
    Properties
    {
        _ElenaColor ("Hand colour", 2D) = "white" {}
        _DonorColor ("Arm colour", 2D) = "white" {}
        _PalmToneScale ("Hand colour balance", Vector) = (1, 1, 1, 1)
        _Smoothness ("Skin smoothness", Range(0, 1)) = .18
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        LOD 200

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows addshadow
        #pragma target 3.0
        #include "UnityCG.cginc"

        sampler2D _ElenaColor;
        sampler2D _DonorColor;
        half4 _PalmToneScale;
        half _Smoothness;

        struct Input
        {
            float2 uv_ElenaColor;
            float2 uv2_DonorColor;
            fixed4 skin : COLOR;
        };

        void surf(Input IN, inout SurfaceOutputStandard surface)
        {
            half3 bridgeTone = IN.skin.rgb;
            #ifndef UNITY_COLORSPACE_GAMMA
            bridgeTone = GammaToLinearSpace(bridgeTone);
            #endif
            // Use the original hand texture at the shared edge. Ease out its
            // detail over the last rings of the bridge following the wrist.
            half detail = smoothstep(.92h, .99h, IN.skin.a);
            half3 palm = lerp(bridgeTone, tex2D(_ElenaColor, IN.uv_ElenaColor).rgb, detail);
            half bridge = smoothstep(0, .99h, IN.skin.a);
            surface.Albedo = lerp(tex2D(_DonorColor, IN.uv2_DonorColor).rgb,
                saturate(palm * _PalmToneScale.rgb), bridge);
            surface.Metallic = 0;
            surface.Smoothness = _Smoothness;
            surface.Alpha = 1;
        }
        ENDCG
    }
    Fallback "Standard"
}
