// MV-1611: Max's toon shader - 2-band cel lighting, camera-side rim, inverted-hull outline, and
// vertex-shader hair sway. Hand-written ShaderLab (code, not a Shader Graph blob).
//
// The sway maths below is mirrored 1:1 by MaxToon.HairWeight / MaxToon.HairOffset in C# so EditMode can
// assert the resolved offset; change one, change the other.
//
// _BaseColor (tint, white) and _EmissionColor keep the names gameplay's hit-flash MaterialPropertyBlock
// writes (MV-1071). Metallic / roughness maps are ignored on purpose.
Shader "MaxWorlds/MaxToon"
{
    Properties
    {
        _BaseMap        ("Base Map", 2D) = "white" {}
        _BumpMap        ("Normal Map", 2D) = "bump" {}
        _BaseColor      ("Base Tint", Color) = (1,1,1,1)
        _EmissionColor  ("Emission Color", Color) = (0,0,0,0)
        _RimColor       ("Rim Color", Color) = (0.7490196, 0.9019608, 1, 1)   // #BFE6FF
        _RimStrength    ("Rim Strength", Range(0, 1)) = 0.35
        _OutlineColor   ("Outline Color", Color) = (0.0588235, 0.0784314, 0.1019608, 1)   // #0F141A
        _OutlineWidth   ("Outline Width (m)", Float) = 0.012
        _AmbientFloor   ("Ambient Floor", Range(0, 1)) = 0.35
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_BaseMap);  SAMPLER(sampler_BaseMap);
        TEXTURE2D(_BumpMap);  SAMPLER(sampler_BumpMap);

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            float4 _BaseColor;
            float4 _EmissionColor;
            float4 _RimColor;
            float  _RimStrength;
            float4 _OutlineColor;
            float  _OutlineWidth;
            float  _AmbientFloor;
        CBUFFER_END

        // Set by MaxModelRig every pose (Shader.SetGlobal*).
        float4 _MaxHair;    // x = world Y of the eyebrow line (weight 0), y = world Y of the hair tips (weight 1)
        float4 _MaxWind;    // xyz = wind direction (unit)
        float4 _MaxMove;    // xyz = direction OPPOSITE the move (unit, hair trails), w = speed01

        // Mirror of MaxToon.HairWeight / HairOffset.
        float HairWeight(float worldY, float luma)
        {
            float h = saturate((worldY - _MaxHair.x) / max(_MaxHair.y - _MaxHair.x, 1e-4));
            float hairMask = 1.0 - smoothstep(0.10, 0.22, luma);   // near-black albedo only: skin, face, cloth stay put
            return h * hairMask;
        }

        float3 HairOffset(float weight)
        {
            float idle = 0.03 * sin(_Time.y * 6.2831853 * 0.6 - weight * 1.5);
            return weight * (_MaxWind.xyz * idle + _MaxMove.xyz * (0.06 * _MaxMove.w));
        }

        float3 SwayWS(float3 positionWS, float2 uv)
        {
            float luma = dot(SAMPLE_TEXTURE2D_LOD(_BaseMap, sampler_BaseMap, uv, 0).rgb, float3(0.299, 0.587, 0.114));
            return positionWS + HairOffset(HairWeight(positionWS.y, luma));
        }
        ENDHLSL

        // Outline: inverted hull, 0.012 m in world space along the normal, front faces culled. No post-process.
        Pass
        {
            Name "Outline"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Cull Front
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex OutlineVert
            #pragma fragment OutlineFrag

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; };

            Varyings OutlineVert(Attributes IN)
            {
                Varyings OUT;
                float3 p = TransformObjectToWorld(IN.positionOS.xyz);
                float3 n = TransformObjectToWorldNormal(IN.normalOS);
                p = SwayWS(p, TRANSFORM_TEX(IN.uv, _BaseMap)) + n * _OutlineWidth;
                OUT.positionCS = TransformWorldToHClip(p);
                return OUT;
            }

            half4 OutlineFrag(Varyings IN) : SV_Target { return half4(_OutlineColor.rgb, 1); }
            ENDHLSL
        }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex LitVert
            #pragma fragment LitFrag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _SHADOWS_SOFT

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 tangentOS : TANGENT; float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float3 tangentWS : TEXCOORD3;
                float3 bitangentWS : TEXCOORD4;
            };

            Varyings LitVert(Attributes IN)
            {
                Varyings OUT;
                float2 uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                float3 p = SwayWS(TransformObjectToWorld(IN.positionOS.xyz), uv);
                VertexNormalInputs nrm = GetVertexNormalInputs(IN.normalOS, IN.tangentOS);
                OUT.positionWS = p;
                OUT.positionCS = TransformWorldToHClip(p);
                OUT.uv = uv;
                OUT.normalWS = nrm.normalWS;
                OUT.tangentWS = nrm.tangentWS;
                OUT.bitangentWS = nrm.bitangentWS;
                return OUT;
            }

            half4 LitFrag(Varyings IN) : SV_Target
            {
                float3 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv).rgb * _BaseColor.rgb;
                float3 nTS = UnpackNormal(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, IN.uv));
                float3 N = normalize(mul(nTS, float3x3(normalize(IN.tangentWS), normalize(IN.bitangentWS), normalize(IN.normalWS))));
                float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));

                Light mainLight = GetMainLight(TransformWorldToShadowCoord(IN.positionWS));
                float ndl = saturate(dot(N, mainLight.direction)) * mainLight.shadowAttenuation;

                // two bands: lit / shade (shade = albedo x 0.62, tilted ~8 degrees toward blue)
                float band = smoothstep(0.42, 0.58, ndl);
                float3 shade = albedo * 0.62 * float3(0.93, 0.98, 1.08);
                float3 cel = lerp(shade, albedo, band);

                // scene light level scales the result, but never below the ambient floor (dark Mothership)
                float3 ambient = SampleSH(N);
                float level = saturate(dot(ambient + mainLight.color, float3(0.3333, 0.3333, 0.3333)));
                float3 col = max(cel * level, albedo * _AmbientFloor);

                // soft rim from the camera side
                float rim = pow(1.0 - saturate(dot(N, V)), 3.0);
                col += _RimColor.rgb * rim * _RimStrength;

                col += _EmissionColor.rgb;
                return half4(col, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; };

            Varyings ShadowVert(Attributes IN)
            {
                Varyings OUT;
                float3 p = TransformObjectToWorld(IN.positionOS.xyz);
                float3 n = TransformObjectToWorldNormal(IN.normalOS);
                OUT.positionCS = TransformWorldToHClip(ApplyShadowBias(p, n, _LightDirection));
                return OUT;
            }
            half4 ShadowFrag(Varyings IN) : SV_Target { return 0; }
            ENDHLSL
        }
    }
    Fallback "Universal Render Pipeline/Lit"
}
