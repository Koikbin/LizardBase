// 螞蟻的光芒:面向鏡頭的小方片,中間亮、往外淡掉的圓形光暈。
// 混合用「預乘透明」(One, OneMinusSrcAlpha):很多個疊在一起會趨近 _Color 的顏色(黃白色),不會像純加法那樣疊成一團白。
// _Color.a = 不透明度;rgb 超過 1 時會比背景更亮(閃光用)。
// AntSwarm 用 Graphics.RenderMeshInstanced 一次畫完;顏色和亮度由材質的 _Color 控制。
// 放在 Resources 底下,打包時一定會帶進去。支援 Quest 雙眼單通道(和 LateralTunnel 同樣寫法)。
Shader "AntLaunch/GlowHalo"
{
    Properties
    {
        _Color ("Color", Color) = (1, 0.92, 0.6, 1)
        _Falloff ("Falloff", Range(0.5, 6)) = 2
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+100" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Blend One OneMinusSrcAlpha
            Cull Off
            ZWrite Off
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
                float _Falloff;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                o.uv = input.uv;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float d = length(i.uv - 0.5) * 2.0;          // 中心 0,邊緣 1
                float a = pow(saturate(1.0 - d), _Falloff) * saturate(_Color.a);
                return half4(_Color.rgb * a, a);
            }
            ENDHLSL
        }
    }
}
