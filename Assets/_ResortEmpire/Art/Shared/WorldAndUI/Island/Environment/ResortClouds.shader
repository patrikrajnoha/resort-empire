Shader "ResortEmpire/Environment/Clouds"
{
    Properties
    {
        [PerRendererData] _MainTex ("UI Texture", 2D) = "white" {}
        _SunlitColor ("Sunlit Color", Color) = (1, 0.99, 0.96, 1)
        _ShadowColor ("Shadow Color", Color) = (0.66, 0.82, 0.91, 1)
        _Opacity ("Opacity", Range(0, 1)) = 0.78
        _DriftSpeed ("Wind Speed", Range(0, 0.2)) = 0.038
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend One OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 2.0
            #include "UnityCG.cginc"

            struct Attributes
            {
                float4 vertex : POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                half opacity : TEXCOORD1;
            };

            half4 _SunlitColor;
            half4 _ShadowColor;
            half _Opacity;
            float _DriftSpeed;

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.position = UnityObjectToClipPos(input.vertex);
                output.uv = input.uv;
                output.opacity = input.color.a;
                return output;
            }

            float Hash(float value)
            {
                value = frac(value * 0.1031);
                value *= value + 33.33;
                return frac(value * (value + value));
            }

            float SmoothUnion(float first, float second)
            {
                const float softness = 0.07;
                float overlap = max(softness - abs(first - second), 0.0);
                return min(first, second) - overlap * overlap * (0.25 / softness);
            }

            half4 CloudLayer(float2 position, float height, float seed, half strength)
            {
                // Each cloud stays inside its cell, so moving across cell boundaries never cuts a puff.
                float cell = floor(position.x);
                float random = Hash(cell + seed);
                float variation = Hash(cell + seed + 19.37);
                float phase = cell * 1.7 + seed + _Time.y * 0.15;
                float breath = sin(phase);
                float2 p = float2(frac(position.x) - lerp(0.46, 0.54, variation),
                    position.y - height - (random - 0.5) * 0.28 + breath * 0.035);
                p.y *= 0.72;

                float body = length((p - float2(0.0, -0.035)) * float2(0.77, 1.65)) - 0.215;
                float left = length(p - float2(-0.177, -0.025)) - lerp(0.115, 0.163, random);
                float crest = length(p - float2(lerp(-0.06, 0.08, variation), 0.111))
                    - lerp(0.136, 0.211, random);
                float right = length(p - float2(0.193, 0.012)) - lerp(0.104, 0.154, variation);
                float distance = SmoothUnion(SmoothUnion(body, left), SmoothUnion(crest, right));
                distance += sin(p.x * 47.0 + p.y * 31.0 + phase) * 0.009;

                half alpha = (1.0 - smoothstep(-0.035, 0.061, distance)) * strength;
                half light = smoothstep(-0.14, 0.22, p.y - p.x * 0.25);
                half3 color = lerp(_ShadowColor.rgb, _SunlitColor.rgb, light);
                return half4(color * alpha, alpha);
            }

            half4 frag(Varyings input) : SV_Target
            {
                float aspect = _ScreenParams.x / _ScreenParams.y;
                float x = (input.uv.x - 0.5) * aspect;
                float wind = _Time.y * _DriftSpeed;
                half4 distant = CloudLayer(float2(x * 2.5 - wind * 0.6 + 0.79, input.uv.y * 1.28),
                    1.0, 18.6, 0.49);
                half4 nearby = CloudLayer(float2(x * 1.53 - wind + 0.43, input.uv.y),
                    0.66, 44.1, 0.91);
                half fade = smoothstep(0.04, 0.3, input.uv.y) * input.opacity * _Opacity;
                return (nearby + distant * (1.0 - nearby.a)) * fade;
            }
            ENDCG
        }
    }
}
