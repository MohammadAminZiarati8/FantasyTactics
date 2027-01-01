Shader "Fantasy Tactics/Ring"
{
    Properties { _Tint ("Tint", Color) = (1, 1, 1, 1) }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-75" }
        Pass
        {
            Name "Ring"
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            Stencil { Ref 1 ReadMask 1 Comp NotEqual }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
            CBUFFER_END

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 colour : COLOR;
            };

            Varyings Vert(float3 positionOS : POSITION, float2 uv : TEXCOORD0)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(positionOS);
                output.colour = half4(_Tint.rgb * uv.x, _Tint.a);
                if (uv.y < 0)
                    output.colour.a = (uv.y + 2) * 0.6;
                // Keep the tip readable over the wearer's back, still masked by obstacles.
                if (uv.y > 0.5)
                {
                    output.positionCS.z = UNITY_NEAR_CLIP_VALUE * output.positionCS.w;
                    output.colour.a = 1;
                }
                return output;
            }

            half4 Frag(Varyings input) : SV_Target { return input.colour; }
            ENDHLSL
        }
    }
}
