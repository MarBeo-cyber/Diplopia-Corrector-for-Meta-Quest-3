Shader "DilopiaCorrector/BinocularCorrection"
{
    // =========================================================================
    // BinocularCorrection.shader
    //
    // Per-eye post-process shader that corrects binocular diplopia by applying:
    //   - UV translation  (horizontal / vertical image shift)
    //   - UV rotation     (torsional / cyclo correction)
    //   - UV scale        (aniseikonia correction — unequal image sizes)
    //   - Strength blend  (smooth 0→1 activation, partial correction in rehab)
    //
    // Applied independently to left and right eye render textures via
    // CorrectionEngine.OnRenderImage().
    // =========================================================================

    Properties
    {
        _MainTex        ("Source Texture",          2D)     = "white" {}
        _UVOffset       ("UV Offset (XY)",          Vector) = (0, 0, 0, 0)
        _RotationAngle  ("Rotation Angle (rad)",    Float)  = 0.0
        _Scale          ("UV Scale (XY)",           Vector) = (1, 1, 1, 1)
        _CorrectionStrength ("Correction Strength", Range(0,1)) = 1.0
        _BorderColor    ("Edge Fill Color",         Color)  = (0, 0, 0, 1)
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        LOD 100
        ZWrite Off
        Cull Off

        Pass
        {
            Name "BinocularCorrectionPass"

            HLSLPROGRAM
            #pragma vertex   vert
            #pragma fragment frag
            #pragma target   3.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            // ── Uniforms ─────────────────────────────────────────────────────
            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            float4 _UVOffset;           // XY: translation in UV space
            float  _RotationAngle;      // radians
            float4 _Scale;              // XY: scale factors (1,1 = no change)
            float  _CorrectionStrength; // 0 = no correction, 1 = full
            float4 _BorderColor;        // colour shown when UV goes out of [0,1]

            // ── Vertex ───────────────────────────────────────────────────────
            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv          : TEXCOORD0;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                return OUT;
            }

            // ── UV Transform ─────────────────────────────────────────────────
            //
            // Transform order (applied around UV centre 0.5, 0.5):
            //   1. Centre the UV space (subtract 0.5)
            //   2. Apply scale
            //   3. Apply rotation
            //   4. Restore centre (add 0.5)
            //   5. Apply translation offset
            //
            float2 ApplyCorrection(float2 uv,
                                   float2 offset,
                                   float  angle,
                                   float2 scale)
            {
                // 1. Move to centre
                float2 centred = uv - 0.5;

                // 2. Scale
                centred *= scale;

                // 3. Rotate
                float sinA, cosA;
                sincos(angle, sinA, cosA);
                float2 rotated = float2(
                    centred.x * cosA - centred.y * sinA,
                    centred.x * sinA + centred.y * cosA
                );

                // 4. Restore centre + translate
                return rotated + 0.5 + offset;
            }

            // ── Fragment ─────────────────────────────────────────────────────
            half4 frag(Varyings IN) : SV_Target
            {
                // Original (uncorrected) sample
                half4 original = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uv);

                // Corrected UV
                float2 correctedUV = ApplyCorrection(
                    IN.uv,
                    _UVOffset.xy,
                    _RotationAngle,
                    _Scale.xy
                );

                // Out-of-bounds fill (black edge instead of texture wrap artefacts)
                bool oob = correctedUV.x < 0.0 || correctedUV.x > 1.0 ||
                           correctedUV.y < 0.0 || correctedUV.y > 1.0;

                half4 corrected = oob
                    ? _BorderColor
                    : SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, correctedUV);

                // Blend: 0 = passthrough, 1 = full correction
                return lerp(original, corrected, _CorrectionStrength);
            }

            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
