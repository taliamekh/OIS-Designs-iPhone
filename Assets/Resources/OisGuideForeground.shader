Shader "OIS/Adaptive Guide Foreground"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite",2D)="white" {}
        _Color ("Tint",Color)=(1,1,1,1)
        _OisGuideArea ("Representative scene area",Vector)=(.5,.5,.1,.1)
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
            #pragma target 3.0
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"
            #include "OisGuideInk.cginc"
            sampler2D _MainTex;
            float4 _MainTex_ST, _ClipRect, _TextureSampleAdd, _Color;
            struct Vertex { float4 position:POSITION; float4 color:COLOR; float2 uv:TEXCOORD0; float4 ends:TEXCOORD1; float4 flags:TEXCOORD2; };
            struct Pixel { float4 position:SV_POSITION; float4 color:COLOR; float2 uv:TEXCOORD0; float2 world:TEXCOORD1; float4 screen:TEXCOORD2; float4 area:TEXCOORD3; float adapt:TEXCOORD4; };
            Pixel vert(Vertex v)
            {
                Pixel p; UNITY_INITIALIZE_OUTPUT(Pixel,p);
                p.position=UnityObjectToClipPos(v.position); p.color=v.color*_Color;
                p.uv=TRANSFORM_TEX(v.uv,_MainTex); p.world=v.position.xy; p.screen=ComputeScreenPos(p.position);
                float4 a=ComputeScreenPos(UnityObjectToClipPos(float4(v.ends.xy,0,1)));
                float4 b=ComputeScreenPos(UnityObjectToClipPos(float4(v.ends.zw,0,1)));
                float2 low=a.xy/a.w, high=b.xy/b.w;
                p.area=float4((low+high)*.5,abs(high-low)); p.adapt=v.flags.w;
                return p;
            }
            half4 frag(Pixel p):SV_Target
            {
                half4 color=(tex2D(_MainTex,p.uv)+_TextureSampleAdd)*p.color;
                if (p.adapt>.5) color.rgb=OisGuideInk(p.screen.xy/p.screen.w,p.area);
                #ifdef UNITY_UI_CLIP_RECT
                color.a*=UnityGet2DClipping(p.world,_ClipRect);
                #endif
                #ifdef UNITY_UI_ALPHACLIP
                clip(color.a-.001);
                #endif
                return color;
            }
            ENDCG
        }
    }
}
