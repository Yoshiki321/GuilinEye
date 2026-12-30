Shader "GuilinEye/A02/BlackKey"
{
    Properties
    {
        _MainTex ("Video Color", 2D) = "black" {}
        _MaskTex ("Alpha Mask", 2D) = "white" {}
        _MaskBlack ("Mask Black", Range(0.0, 0.2)) = 0.03
        _MaskWhite ("Mask White", Range(0.8, 1.0)) = 0.97
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "IgnoreProjector" = "True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            TEXTURE2D(_MaskTex);
            SAMPLER(sampler_MaskTex);
            float4 _MainTex_ST;
            float _MaskBlack;
            float _MaskWhite;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = TRANSFORM_TEX(IN.uv, _MainTex);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half4 c = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uv);
                float m = SAMPLE_TEXTURE2D(_MaskTex, sampler_MaskTex, IN.uv).r;
                float a = clamp((m - _MaskBlack) / max(_MaskWhite - _MaskBlack, 0.0001), 0.0, 1.0);
                return half4(c.rgb, a);
            }
            ENDHLSL
        }
    }
}
