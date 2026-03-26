// UI/CompassFade
// RawImage(나침반 스트립)의 좌우 끝을 알파 페이드로 처리합니다.
// UV 스크롤 중에도 항상 RawImage 좌우 끝 기준으로 페이드가 적용됩니다.

Shader "IronSarcophagus/UI/CompassFade"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)

        // UV 스크롤 파라미터 — RawImageEdgeFade 스크립트가 매 프레임 갱신
        _UVOffsetX ("UV Offset X",  Float) = 0
        _UVWidth   ("UV Width",     Float) = 1

        // 완전 투명 영역 (엣지에서 이 비율까지는 alpha=0 고정)
        _EdgeOffset ("Edge Offset", Range(0, 0.5)) = 0.05
        // 투명→불투명 전환 너비 (offset 이후 부드럽게 채워지는 구간)
        _FadeWidth  ("Fade Width",  Range(0, 0.5)) = 0.12

        // Unity UI 내부용
        _StencilComp     ("Stencil Comparison", Float) = 8
        _Stencil         ("Stencil ID",         Float) = 0
        _StencilOp       ("Stencil Operation",  Float) = 0
        _StencilWriteMask("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask",  Float) = 255
        _ColorMask       ("Color Mask",         Float) = 15
    }

    SubShader
    {
        Tags
        {
            "Queue"           = "Transparent"
            "IgnoreProjector" = "True"
            "RenderType"      = "Transparent"
            "PreviewType"     = "Plane"
            "CanUseSpriteAtlas" = "True"
        }

        Stencil
        {
            Ref       [_Stencil]
            Comp      [_StencilComp]
            Pass      [_StencilOp]
            ReadMask  [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull     Off
        Lighting Off
        ZWrite   Off
        ZTest    [unity_GUIZTestMode]
        Blend    SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            CGPROGRAM
            #pragma vertex   vert
            #pragma fragment frag
            #pragma target   2.0

            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP

            struct appdata_t
            {
                float4 vertex   : POSITION;
                float4 color    : COLOR;
                float2 texcoord : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 vertex        : SV_POSITION;
                fixed4 color         : COLOR;
                float2 texcoord      : TEXCOORD0;
                float4 worldPosition : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            fixed4    _Color;
            fixed4    _TextureSampleAdd;
            float4    _ClipRect;

            float _UVOffsetX;
            float _UVWidth;
            float _EdgeOffset;
            float _FadeWidth;

            v2f vert(appdata_t v)
            {
                v2f OUT;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                OUT.worldPosition = v.vertex;
                OUT.vertex        = UnityObjectToClipPos(OUT.worldPosition);
                OUT.texcoord      = v.texcoord;
                OUT.color         = v.color * _Color;
                return OUT;
            }

            fixed4 frag(v2f IN) : SV_Target
            {
                half4 color = (tex2D(_MainTex, IN.texcoord) + _TextureSampleAdd) * IN.color;

                // UV 스크롤과 무관하게 RawImage 좌우 끝 기준 0~1 정규화
                float normX = saturate((IN.texcoord.x - _UVOffsetX) / max(_UVWidth, 1e-5));

                // offset까지는 alpha=0, 이후 fadeWidth 구간에서 부드럽게 채움
                float fadeL = smoothstep(_EdgeOffset, _EdgeOffset + _FadeWidth, normX);
                float fadeR = smoothstep(1.0 - _EdgeOffset, 1.0 - _EdgeOffset - _FadeWidth, normX);
                color.a *= fadeL * fadeR;

                #ifdef UNITY_UI_CLIP_RECT
                color.a *= UnityGet2DClipping(IN.worldPosition.xy, _ClipRect);
                #endif

                #ifdef UNITY_UI_ALPHACLIP
                clip(color.a - 0.001);
                #endif

                return color;
            }
            ENDCG
        }
    }
}
