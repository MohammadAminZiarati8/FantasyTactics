Shader "Fantasy Tactics/Silhouette"
{
    Properties { _Tint ("Tint", Color) = (1, 1, 1, 1) }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-50" }
        Pass
        {
            Name "Silhouette"
            ZWrite Off
            // Consume each marked sample once, even where pieces of equipment overlap.
            Blend SrcAlpha OneMinusSrcAlpha
            ZTest Greater
            Stencil { Ref 1 ReadMask 1 WriteMask 1 Comp Equal Pass Zero }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
            CBUFFER_END

            float4 Vert(float3 positionOS : POSITION) : SV_POSITION
            {
                return TransformObjectToHClip(positionOS);
            }

            half4 Frag() : SV_Target { return _Tint; }
            ENDHLSL
        }
    }
}
