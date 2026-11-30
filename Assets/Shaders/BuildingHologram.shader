Shader "Alpha Project/Building Hologram"
{
    Properties
    {
        [MainColor] _BaseColor("Preview Color", Color) = (0.15, 0.95, 0.35, 0.45)
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
        }

        Pass
        {
            Name "Hologram"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 viewDirection = normalize(_WorldSpaceCameraPos.xyz - input.positionWS);
                float rim = pow(1.0 - saturate(abs(dot(normalize(input.normalWS), viewDirection))), 2.0);

                float scanPhase = frac(input.positionWS.y * 3.0 - _Time.y * 0.9);
                float scan = pow(1.0 - abs(scanPhase * 2.0 - 1.0), 16.0);

                float2 gridPhase = frac(input.positionWS.xz * 2.0);
                float2 gridDistance = min(gridPhase, 1.0 - gridPhase);
                float grid = 1.0 - smoothstep(0.0, 0.045, min(gridDistance.x, gridDistance.y));

                float pulse = 0.85 + 0.15 * sin(_Time.y * 3.5);
                float alpha = _BaseColor.a * saturate(0.45 + 0.55 * rim + 0.45 * scan + 0.2 * grid) * pulse;
                float3 color = _BaseColor.rgb * (1.0 + 0.9 * rim + 0.8 * scan + 0.25 * grid);
                return half4(color, alpha);
            }
            ENDHLSL
        }
    }
}
