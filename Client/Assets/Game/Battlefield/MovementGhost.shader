Shader "Fantasy Tactics/Movement Ghost"
{
    Properties
    {
        _MainTex ("Palette", 2D) = "white" {}
        _Tint ("Tint", Color) = (.42, .89, 1, .58)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        TEXTURE2D(_MainTex);
        SAMPLER(sampler_MainTex);
        CBUFFER_START(UnityPerMaterial)
            half4 _Tint;
        CBUFFER_END

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float2 uv : TEXCOORD0;
            half rim : TEXCOORD1;
        };

        Varyings Vert(float3 positionOS : POSITION, float3 normalOS : NORMAL, float2 uv : TEXCOORD0)
        {
            Varyings output;
            output.positionCS = TransformObjectToHClip(positionOS);
            output.uv = uv;
            half facing = saturate(dot(TransformObjectToWorldNormal(normalOS), -GetViewForwardDir()));
            output.rim = (1 - facing) * (1 - facing);
            return output;
        }

        half4 Frag(Varyings input) : SV_Target
        {
            half3 body = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv).rgb;
            return half4(lerp(body, _Tint.rgb, .38) + input.rim * .55, _Tint.a);
        }
        ENDHLSL

        // Resolve overlapping armour and equipment before blending the visible surface once.
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            ColorMask 0
            ZWrite On
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            ZTest Equal
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            ENDHLSL
        }
    }
}
