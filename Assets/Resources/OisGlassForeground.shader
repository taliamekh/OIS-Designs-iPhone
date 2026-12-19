Shader "OIS/Adaptive Glass Foreground"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite",2D)="white" {}
        _Color ("Tint",Color)=(1,1,1,1)
        _OisAdaptArea ("Glass sampling area",Vector)=(.5,.5,.1,.1)
        _OisAdaptDensity ("Glass density",Float)=.23
        _OisAdaptLayer ("Glass layer",Float)=0
        _OisAdaptFill ("Intervening UI fill",Color)=(0,0,0,0)
        _StencilComp ("Stencil Comparison",Float)=8
        _Stencil ("Stencil ID",Float)=0
        _StencilOp ("Stencil Operation",Float)=0
        _StencilWriteMask ("Stencil Write Mask",Float)=255
        _StencilReadMask ("Stencil Read Mask",Float)=255
        _ColorMask ("Color Mask",Float)=15
        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Use Alpha Clip",Float)=0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "CanUseSpriteAtlas"="True" }
        Stencil { Ref [_Stencil] Comp [_StencilComp] Pass [_StencilOp] ReadMask [_StencilReadMask] WriteMask [_StencilWriteMask] }
        Cull Off Lighting Off ZWrite Off ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"
            #include "OisGlassCommon.cginc"
            sampler2D _MainTex;
            float4 _MainTex_ST, _ClipRect, _TextureSampleAdd, _Color, _OisAdaptArea, _OisAdaptFill;
            float _OisAdaptDensity, _OisAdaptLayer;
            struct Vertex { float4 position:POSITION; float4 color:COLOR; float2 uv:TEXCOORD0; };
            struct Pixel { float4 position:SV_POSITION; float4 color:COLOR; float2 uv:TEXCOORD0; float2 world:TEXCOORD1; };
            Pixel vert(Vertex v)
            {
                Pixel p; p.position=UnityObjectToClipPos(v.position); p.color=v.color*_Color;
                p.uv=TRANSFORM_TEX(v.uv,_MainTex); p.world=v.position.xy; return p;
            }
            half4 frag(Pixel p):SV_Target
            {
                half alpha=(tex2D(_MainTex,p.uv)+_TextureSampleAdd).a*p.color.a;
                #ifdef UNITY_UI_CLIP_RECT
                alpha*=UnityGet2DClipping(p.world,_ClipRect);
                #endif
                #ifdef UNITY_UI_ALPHACLIP
                clip(alpha-.001);
                #endif
                return half4(OisGlassInkOverFill(_OisAdaptArea,_OisAdaptDensity,_OisAdaptLayer,_OisAdaptFill),alpha);
            }
            ENDCG
        }
    }
}
