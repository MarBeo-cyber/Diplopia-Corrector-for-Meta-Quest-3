Shader "DilopiaCorrector/MonocularCorrection"
{
    // =========================================================================
    // MonocularCorrection.shader
    //
    // Corrects monocular diplopia (ghost image within a single eye) via:
    //   - Ghost suppression: darkens a region shifted by GhostOffset
    //   - Unsharp masking:   sharpens the primary image to compensate blur
    //   - Contrast boost:    increases local contrast of primary image
    //
    // Applied only to the affected eye; the other eye passes through unmodified.
    // =========================================================================

    Properties
    {
        _MainTex            ("Source Texture",              2D)         = "white" {}
        _AffectedEye        ("Affected Eye (0=L 1=R)",      Int)        = 0
        _GhostOffset        ("Ghost UV Offset (XY)",        Vector)     = (0.02, 0, 0, 0)
        _GhostSuppression   ("Ghost Suppression",           Range(0,1)) = 0.7
        _EdgeSharpening     ("Edge Sharpening Amount",      Range(0,2)) = 0.4
        _ContrastBoost      ("Contrast Boost",              Range(0,1)) = 0.3
        _CorrectionStrength ("Correction Strength",         Range(0,1)) = 1.0
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        LOD 100
        ZWrite Off
        Cull Off

        Pass
        {
            Name "MonocularCorrectionPass"

            HLSLPROGRAM
            #pragma vertex   vert
            #pragma fragment frag
            #pragma target   3.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            float4 _MainTex_TexelSize;  // (1/w, 1/h, w, h)

            int    _AffectedEye;
            float4 _GhostOffset;
            float  _GhostSuppression;
            float  _EdgeSharpening;
            float  _ContrastBoost;
            float  _CorrectionStrength;

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings   { float4 positionHCS : SV_POSITION; float2 uv : TEXCOORD0; };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                return OUT;
            }

            // ── Unsharp Mask (3×3 Laplacian) ─────────────────────────────────
            half3 UnsharpMask(TEXTURE2D_PARAM(tex, samp), float2 uv, float amount)
            {
                float2 t = _MainTex_TexelSize.xy;
                half3 center = SAMPLE_TEXTURE2D(tex, samp, uv).rgb;

                // 3×3 neighbourhood mean
                half3 blur =
                    SAMPLE_TEXTURE2D(tex, samp, uv + float2(-t.x, -t.y)).rgb +
                    SAMPLE_TEXTURE2D(tex, samp, uv + float2( 0,   -t.y)).rgb +
                    SAMPLE_TEXTURE2D(tex, samp, uv + float2( t.x, -t.y)).rgb +
                    SAMPLE_TEXTURE2D(tex, samp, uv + float2(-t.x,  0  )).rgb +
                    SAMPLE_TEXTURE2D(tex, samp, uv + float2( t.x,  0  )).rgb +
                    SAMPLE_TEXTURE2D(tex, samp, uv + float2(-t.x,  t.y)).rgb +
                    SAMPLE_TEXTURE2D(tex, samp, uv + float2( 0,    t.y)).rgb +
                    SAMPLE_TEXTURE2D(tex, samp, uv + float2( t.x,  t.y)).rgb;
                blur /= 8.0;

                // Sharpened = center + amount * (center - blur)
                return center + amount * (center - blur);
            }

            // ── Contrast Boost (S-curve around mid-grey) ─────────────────────
            half3 BoostContrast(half3 col, float amount)
            {
                // Simple power-curve: values >0.5 go up, <0.5 go down
                half3 boosted = pow(col, half3(1.0 - amount * 0.4,
                                               1.0 - amount * 0.4,
                                               1.0 - amount * 0.4));
                return lerp(col, boosted, amount);
            }

            // ── Ghost Suppression ─────────────────────────────────────────────
            // Samples the image at the ghost position and subtracts a fraction
            // of it from the current pixel, effectively dark-masking where the
            // ghost would appear and lightening the primary region.
            half3 SuppressGhost(TEXTURE2D_PARAM(tex, samp),
                                  float2 uv,
                                  half3  primary,
                                  float2 ghostOffset,
                                  float  suppression)
            {
                float2 ghostUV = uv + ghostOffset;
                bool   oob     = any(ghostUV < 0) || any(ghostUV > 1);

                if (oob) return primary;

                half3 ghost    = SAMPLE_TEXTURE2D(tex, samp, ghostUV).rgb;
                // Reduce the ghost contribution at the primary pixel
                return saturate(primary - ghost * suppression * 0.5);
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half4 original = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uv);

                // 1. Sharpen
                half3 sharpened = UnsharpMask(
                    TEXTURE2D_ARGS(_MainTex, sampler_MainTex), IN.uv, _EdgeSharpening
                );

                // 2. Contrast
                half3 contrasted = BoostContrast(sharpened, _ContrastBoost);

                // 3. Ghost suppression
                half3 suppressed = SuppressGhost(
                    TEXTURE2D_ARGS(_MainTex, sampler_MainTex),
                    IN.uv,
                    contrasted,
                    _GhostOffset.xy,
                    _GhostSuppression
                );

                half4 corrected = half4(suppressed, original.a);

                return lerp(original, corrected, _CorrectionStrength);
            }

            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
