Shader "ResortEmpire/UI/Ocean Waves"
{
    Properties
    {
        [PerRendererData] _MainTex ("Retouched ocean", 2D) = "white" {}
        _FlowTex ("Original frame motion", 2D) = "gray" {}
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Blend SrcAlpha OneMinusSrcAlpha
        Cull Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 2.5
            #include "UnityCG.cginc"

            struct Attributes
            {
                float4 vertex : POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 vertex : SV_POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            sampler2D _MainTex;
            sampler2D _FlowTex;
            float _OceanElapsedCycles;

            float2 FlowFrame(float2 uv, float frame)
            {
                float column = fmod(frame, 5.0);
                float row = floor(frame / 5.0);
                // The flow tiles are 384 x 288; avoid sampling a neighbouring tile.
                float2 safeUv = clamp(uv, float2(0.5 / 384.0, 0.5 / 288.0),
                    float2(1.0 - 0.5 / 384.0, 1.0 - 0.5 / 288.0));
                float2 encoded = tex2D(_FlowTex, (safeUv + float2(column, 1.0 - row)) / float2(5.0, 2.0)).rg;
                // Displacements were measured in 768 x 576 image pixels.
                float2 pixels = (encoded * 255.0 - 128.0) / 15.0;
                return pixels * float2(1.0 / 768.0, -1.0 / 576.0);
            }

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.vertex = UnityObjectToClipPos(input.vertex);
                output.color = input.color;
                output.uv = input.uv;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                half4 baseColor = tex2D(_MainTex, input.uv);
                // Play all ten original frames in order, including 10 -> 1.
                // Cubic interpolation makes the velocity continuous at frame
                // boundaries and at the six-second loop seam.
                float frameTime = frac(_OceanElapsedCycles) * 10.0;
                float frame = floor(frameTime);
                float t = frac(frameTime);
                float2 p0 = FlowFrame(input.uv, fmod(frame + 9.0, 10.0));
                float2 p1 = FlowFrame(input.uv, frame);
                float2 p2 = FlowFrame(input.uv, fmod(frame + 1.0, 10.0));
                float2 p3 = FlowFrame(input.uv, fmod(frame + 2.0, 10.0));
                float2 flow = 0.5 * ((2.0 * p1) + (-p0 + p2) * t +
                    (2.0 * p0 - 5.0 * p1 + 4.0 * p2 - p3) * t * t +
                    (-p0 + 3.0 * p1 - 3.0 * p2 + p3) * t * t * t);
                half water = smoothstep(0.02, 0.19, baseColor.b - baseColor.r);
                // Move the sharp source image itself. The colour mask anchors
                // rocks and keeps the existing composition unchanged.
                half3 movingWater = tex2D(_MainTex, saturate(input.uv - flow)).rgb;
                return half4(lerp(baseColor.rgb, movingWater, water), baseColor.a) * input.color;
            }
            ENDCG
        }
    }
}
