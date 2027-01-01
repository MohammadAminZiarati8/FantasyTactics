Shader "Fantasy Tactics/ObstacleMask"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-100" }
        Pass
        {
            Name "ObstacleMask"
            ZWrite Off
            // Bit 0 is user-reserved in both URP renderers. Mark only visible obstacle samples.
            ColorMask 0
            ZTest Equal
            Stencil { Ref 1 WriteMask 1 Comp Always Pass Replace }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            float4 Vert(float3 positionOS : POSITION) : SV_POSITION
            {
                return TransformObjectToHClip(positionOS);
            }

            half4 Frag() : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
