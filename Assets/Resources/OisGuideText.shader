// TMP mobile SDF coverage, bold weight and masking; one adaptive ink, with no outline/underlay path.
Shader "OIS/Adaptive Guide Text"
{
    Properties
    {
        _OisGuideArea ("Representative scene area",Vector)=(.5,.5,.1,.1)
        _FaceColor ("Face Color",Color)=(1,1,1,1)
        _FaceDilate ("Face Dilate",Range(-1,1))=0
        _OutlineWidth ("Outline disabled",Float)=0
        _OutlineSoftness ("Outline softness disabled",Float)=0
        _UnderlayColor ("Underlay disabled",Color)=(0,0,0,0)
        _WeightNormal ("Weight Normal",Float)=0
        _WeightBold ("Weight Bold",Float)=.5
        _ShaderFlags ("Flags",Float)=0
        _ScaleRatioA ("Scale Ratio A",Float)=1
        _ScaleRatioB ("Scale Ratio B",Float)=1
        _ScaleRatioC ("Scale Ratio C",Float)=1
        _MainTex ("Font Atlas",2D)="white" {}
        _TextureWidth ("Texture Width",Float)=512
        _TextureHeight ("Texture Height",Float)=512
        _GradientScale ("Gradient Scale",Float)=5
        _ScaleX ("Scale X",Float)=1
        _ScaleY ("Scale Y",Float)=1
        _PerspectiveFilter ("Perspective Correction",Range(0,1))=.875
        _Sharpness ("Sharpness",Range(-1,1))=0
        _VertexOffsetX ("Vertex Offset X",Float)=0
        _VertexOffsetY ("Vertex Offset Y",Float)=0
        _ClipRect ("Clip Rect",Vector)=(-32767,-32767,32767,32767)
        _MaskSoftnessX ("Mask Softness X",Float)=0
        _MaskSoftnessY ("Mask Softness Y",Float)=0
        _StencilComp ("Stencil Comparison",Float)=8
        _Stencil ("Stencil ID",Float)=0
        _StencilOp ("Stencil Operation",Float)=0
        _StencilWriteMask ("Stencil Write Mask",Float)=255
        _StencilReadMask ("Stencil Read Mask",Float)=255
        _ColorMask ("Color Mask",Float)=15
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" }
        Stencil { Ref [_Stencil] Comp [_StencilComp] Pass [_StencilOp] ReadMask [_StencilReadMask] WriteMask [_StencilWriteMask] }
        Cull Off ZWrite Off Lighting Off Fog { Mode Off }
        ZTest [unity_GUIZTestMode]
        Blend One OneMinusSrcAlpha
        ColorMask [_ColorMask]
        Pass
        {
            CGPROGRAM
            // The loading shader draws solid cyan glyph quads on first use.
            #pragma editor_sync_compilation
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile __ UNITY_UI_CLIP_RECT
            #pragma multi_compile __ UNITY_UI_ALPHACLIP
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"
            #include "../TextMesh Pro/Shaders/TMPro_Properties.cginc"
            #include "OisGuideInk.cginc"
            float4 _OisGuideArea;
            float _UIMaskSoftnessX, _UIMaskSoftnessY;
            struct Vertex { float4 position:POSITION; float3 normal:NORMAL; fixed4 color:COLOR; float4 uv:TEXCOORD0; };
            struct Pixel { float4 position:SV_POSITION; float2 uv:TEXCOORD0; half2 sdf:TEXCOORD1; half4 mask:TEXCOORD2; float4 screen:TEXCOORD3; half opacity:COLOR; };
            Pixel vert(Vertex v)
            {
                Pixel p; UNITY_INITIALIZE_OUTPUT(Pixel,p);
                float4 local=v.position; local.xy+=float2(_VertexOffsetX,_VertexOffsetY);
                p.position=UnityObjectToClipPos(local); p.screen=ComputeScreenPos(p.position);
                float2 pixelSize=p.position.w;
                pixelSize/=float2(_ScaleX,_ScaleY)*abs(mul((float2x2)UNITY_MATRIX_P,_ScreenParams.xy));
                float scale=rsqrt(dot(pixelSize,pixelSize))*abs(v.uv.w)*_GradientScale*(_Sharpness+1);
                if (UNITY_MATRIX_P[3][3]==0)
                    scale=lerp(abs(scale)*(1-_PerspectiveFilter),scale,abs(dot(UnityObjectToWorldNormal(v.normal),normalize(WorldSpaceViewDir(local)))));
                float bold=step(v.uv.w,0);
                float weight=(lerp(_WeightNormal,_WeightBold,bold)/4+_FaceDilate)*_ScaleRatioA*.5;
                p.sdf=half2(scale,(.5-weight)*scale-.5);
                p.uv=v.uv.xy; p.opacity=v.color.a*_FaceColor.a;
                float4 clipRect=clamp(_ClipRect,-2e10,2e10);
                half2 softness=half2(max(_UIMaskSoftnessX,_MaskSoftnessX),max(_UIMaskSoftnessY,_MaskSoftnessY));
                p.mask=half4(local.xy*2-clipRect.xy-clipRect.zw,.25/(.25*softness+pixelSize));
                return p;
            }
            half4 frag(Pixel p):SV_Target
            {
                half alpha=saturate(tex2D(_MainTex,p.uv).a*p.sdf.x-p.sdf.y)*p.opacity;
                #ifdef UNITY_UI_CLIP_RECT
                half2 mask=saturate((_ClipRect.zw-_ClipRect.xy-abs(p.mask.xy))*p.mask.zw); alpha*=mask.x*mask.y;
                #endif
                #ifdef UNITY_UI_ALPHACLIP
                clip(alpha-.001);
                #endif
                return half4(OisGuideInk(p.screen.xy/p.screen.w,_OisGuideArea)*alpha,alpha);
            }
            ENDCG
        }
    }
}
