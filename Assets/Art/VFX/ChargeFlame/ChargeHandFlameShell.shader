// The Charge fire burning on a hand: the hand's own skinned mesh drawn a second time,
// pushed a few millimetres out along its normals, as additive fire. The same colours and
// rising noise as the stored Charge cards' fire, but it lives only on the hand's surface:
// it rims the silhouette, crawls over the skin in rising patches and licks a little
// outward, and never spreads onto the table.
//
// It is drawn by its own renderer that shares the hand's bones, so it follows every
// finger and never touches the hand's own material.
Shader "Shields/Charge Hand Flame Shell"
{
    Properties
    {
        [HDR] _CoreColor ("Core Colour", Color) = (1.5, 0.65, 3, 1)
        [HDR] _FlameColor ("Flame Colour", Color) = (0.75, 0.1, 2.3, 1)
        [HDR] _TipColor ("Tip Colour", Color) = (0.25, 0, 0.9, 1)

        _Intensity ("Intensity", Float) = 1.3
        _NoiseScale ("Noise Scale (per metre)", Float) = 60
        _RiseSpeed ("Rise Speed (metres per second)", Float) = 0.09
        _Inflate ("Shell Offset (metres)", Float) = 0.0015
        _Lick ("Flame Lick (metres)", Float) = 0.006
        _RimPower ("Silhouette Rim Power", Float) = 1.8
        _Cover ("Surface Cover", Range(0, 1)) = 0.55

        // Set per hand by ChargeHandFlame.
        _Ignite ("Ignite", Range(0, 1)) = 1
        _Seed ("Seed", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "ChargeHandFlame"
            Tags { "LightMode" = "UniversalForward" }

            Blend One One
            ZWrite Off
            ZTest LEqual
            Cull Back

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _CoreColor;
                float4 _FlameColor;
                float4 _TipColor;
                float _Intensity;
                float _NoiseScale;
                float _RiseSpeed;
                float _Inflate;
                float _Lick;
                float _RimPower;
                float _Cover;
                float _Ignite;
                float _Seed;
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

            float Hash(float3 p)
            {
                p = frac(p * 0.3183099 + 0.1);
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }

            float Noise(float3 x)
            {
                float3 i = floor(x);
                float3 f = frac(x);
                f = f * f * (3.0 - 2.0 * f);

                return lerp(
                    lerp(lerp(Hash(i + float3(0, 0, 0)), Hash(i + float3(1, 0, 0)), f.x),
                         lerp(Hash(i + float3(0, 1, 0)), Hash(i + float3(1, 1, 0)), f.x), f.y),
                    lerp(lerp(Hash(i + float3(0, 0, 1)), Hash(i + float3(1, 0, 1)), f.x),
                         lerp(Hash(i + float3(0, 1, 1)), Hash(i + float3(1, 1, 1)), f.x), f.y), f.z);
            }

            float Fbm(float3 p)
            {
                float v = 0.5 * Noise(p);
                p = p * 2.03 + 17.1;
                v += 0.25 * Noise(p);
                p = p * 2.01 + 9.7;
                v += 0.125 * Noise(p);
                return v / 0.875;
            }

            // Fire noise in world space, rising, stretched upward like the card fire's tongues.
            float FireNoise(float3 positionWS)
            {
                float3 q = positionWS;
                q.y -= _Time.y * _RiseSpeed;
                q *= _NoiseScale;
                q.y *= 0.45;
                return Fbm(q + _Seed);
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;

                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = normalize(TransformObjectToWorldNormal(input.normalOS));

                // A thin shell over the skin; the noise pushes it a little further out where
                // the fire licks, more on surfaces facing up.
                float lick = Noise(positionWS * _NoiseScale * 0.5 - float3(0, _Time.y * _RiseSpeed * _NoiseScale * 0.5, 0) + _Seed);
                float up = saturate(normalWS.y * 0.5 + 0.5);
                positionWS += normalWS * (_Inflate + _Lick * lick * up) * _Ignite;

                output.positionWS = positionWS;
                output.normalWS = normalWS;
                output.positionCS = TransformWorldToHClip(positionWS);
                return output;
            }

            float3 Ramp(float heat)
            {
                float3 c = lerp(_TipColor.rgb, _FlameColor.rgb, smoothstep(0.0, 0.45, heat));
                return lerp(c, _CoreColor.rgb, smoothstep(0.45, 1.0, heat));
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 normalWS = normalize(input.normalWS);
                float3 viewWS = normalize(GetCameraPositionWS() - input.positionWS);

                // Burns hardest along the silhouette, so the hand reads as wrapped in fire
                // while its face stays readable.
                float rim = pow(1.0 - saturate(abs(dot(normalWS, viewWS))), _RimPower);

                // Rising patches crawling over the skin, and the same noise breaking the
                // silhouette into separate licks so it reads as flame, not a glowing outline.
                float n = FireNoise(input.positionWS);
                float tongues = smoothstep(0.42, 0.72, n);
                float licks = smoothstep(0.3, 0.6, n);

                float heat = saturate(tongues * 0.75 + rim * licks * 0.5);
                float amount = (rim * licks * 1.3 + tongues * _Cover * 0.45) * _Ignite;

                return half4(Ramp(heat) * amount * _Intensity, 0);
            }
            ENDHLSL
        }
    }
}
