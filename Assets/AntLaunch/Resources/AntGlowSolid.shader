// 黏在天敵身上的螞蟻本體:不受光照影響的單色(黃白色),看起來像自己在發光。
// AntSwarm 用 Graphics.RenderMeshInstanced 一次畫完;顏色由材質的 _Color 控制(會跟著光暈一閃一閃)。
// 放在 Resources 底下,打包時一定會帶進去。支援 Quest 雙眼單通道。
Shader "AntLaunch/GlowSolid"
{
    Properties
    {
        _Color ("Color", Color) = (1, 0.9, 0.55, 1)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                return half4(_Color.rgb, 1);
            }
            ENDHLSL
        }
    }
}
