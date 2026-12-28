Shader "ResortEmpire/UI/Island Base Wave Overlay"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _WaveColor ("Wave Color", Color) = (0.82,0.97,1,1)
        _Intensity ("Intensity", Range(0,1)) = 0.38
        _Speed ("Speed", Range(0,2)) = 0.25
        _Distortion ("Distortion", Range(0,0.03)) = 0.006
        _Scale ("Motion Scale", Range(1,40)) = 18
    }

    SubShader
    {
        Tags
        {
            "Queue"="Transparent"
            "IgnoreProjector"="True"
            "RenderType"="Transparent"
            "CanUseSpriteAtlas"="True"
        }

        Blend SrcAlpha OneMinusSrcAlpha
        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 2.0
            #include "UnityCG.cginc"

            struct appdata_t
            {
                float4 vertex : POSITION;
                fixed4 color : COLOR;
                float2 texcoord : TEXCOORD0;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                fixed4 color : COLOR;
                float2 texcoord : TEXCOORD0;
            };

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            fixed4 _Color;
            fixed4 _WaveColor;
            fixed _Intensity;
            fixed _Speed;
            fixed _Distortion;
            fixed _Scale;
            float _OceanElapsedCycles;

            v2f vert(appdata_t input)
            {
                v2f output;
                output.vertex = UnityObjectToClipPos(input.vertex);
                output.texcoord = input.texcoord;
                output.color = input.color * _Color;
                return output;
            }

            fixed4 frag(v2f input) : SV_Target
            {
                float2 uv = input.texcoord;
                float time = _OceanElapsedCycles * _Speed * 6.2831853;
                float2 coast = (uv - float2(0.5, 0.5)) * float2(1.0, 1.18);
                float2 outward = normalize(coast + float2(0.0001, 0.0001));
                float along = uv.x * 2.1 - uv.y * 1.6;
                float tide = sin(time + along);
                float swell = sin(time * 0.73 - uv.x * 7.0 + uv.y * 5.0) * 0.22;
                float2 drift = outward * _Distortion * (0.72 * tide + swell);

                // Deform each painted crest independently instead of sliding a
                // fixed ring. Slowly changing phases keep the wash irregular.
                float warpX = sin(uv.y * 52.0 + 1.4 * sin(uv.x * 17.0 - time * 0.61) + time * 0.74);
                float warpY = sin(uv.x * 43.0 + 1.2 * sin(uv.y * 19.0 + time * 0.56) - time * 0.63);
                float2 curl = float2(warpX, warpY) * (_Distortion * 0.28);
                float2 animatedUv = saturate(uv - drift + curl);
                fixed4 foam = tex2D(_MainTex, animatedUv);

                // Gently filter the extracted mask so fine diagonal edges do
                // not look like hard pixels at the camera's different zooms.
                float2 texel = _MainTex_TexelSize.xy * 0.8;
                fixed alphaA = tex2D(_MainTex, saturate(animatedUv + texel)).a;
                fixed alphaB = tex2D(_MainTex, saturate(animatedUv - texel)).a;
                fixed softened = foam.a * 0.60 + (alphaA + alphaB) * 0.20;
                fixed wash = tex2D(_MainTex, saturate(uv - drift * 0.46 - curl * 0.55)).a;
                float pattern = sin(uv.x * 47.0 + uv.y * 24.0 + time * 0.51) *
                                sin(uv.y * 41.0 - uv.x * 20.0 - time * 0.43);
                fixed breakup = lerp(0.68, 1.0, smoothstep(-0.65, 0.55, pattern));
                // Foam patches slowly appear and dissolve at different points
                // around the coast instead of pulsing the whole island together.
                float localPhase = time * 0.72 + uv.x * 13.0 - uv.y * 11.0
                    + 0.9 * sin(uv.x * 23.0 + uv.y * 19.0);
                fixed presence = smoothstep(-0.65, 0.65, sin(localPhase));
                fixed alpha = saturate((softened * 0.88 * breakup + wash * 0.12) * _Intensity * presence);
                fixed3 color = lerp(foam.rgb, _WaveColor.rgb, 0.55) * input.color.rgb;
                return fixed4(color, alpha * _WaveColor.a * input.color.a);
            }
            ENDCG
        }
    }
}
