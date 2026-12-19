Shader "OIS/Mobile Glass Plate"
{
    Properties
    {
        _OisViewport ("Legacy camera viewport", Vector) = (0, 0, 1, 1)
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Stencil { Ref [_Stencil] Comp [_StencilComp] Pass [_StencilOp] ReadMask [_StencilReadMask] WriteMask [_StencilWriteMask] }
        Cull Off ZWrite Off ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"
            #include "OisGlassCommon.cginc"
            float4 _ClipRect;
            struct Vertex { float4 position:POSITION; float4 color:COLOR; float2 uv:TEXCOORD0; float4 shape:TEXCOORD1; float4 area:TEXCOORD2; float4 layer:TEXCOORD3; };
            struct Pixel { float4 position:SV_POSITION; float4 color:COLOR; float2 uv:TEXCOORD0; float4 shape:TEXCOORD1; float4 area:TEXCOORD2; float4 screen:TEXCOORD3; float2 world:TEXCOORD4; float layer:TEXCOORD5; };
            Pixel vert(Vertex v)
            {
                Pixel o;
                o.position=UnityObjectToClipPos(v.position); o.screen=ComputeScreenPos(o.position);
                o.color=v.color; o.uv=v.uv; o.shape=v.shape; o.area=v.area; o.world=v.position.xy; o.layer=v.layer.x;
                return o;
            }
            half4 frag(Pixel p):SV_Target
            {
                float2 local=(p.uv-.5)*p.shape.xy, halfSize=p.shape.xy*.5;
                float radius=min(p.shape.z,min(halfSize.x,halfSize.y));
                float2 corner=abs(local)-halfSize+radius;
                float distance=length(max(corner,0))+min(max(corner.x,corner.y),0)-radius;
                float aa=max(fwidth(distance),.1);
                float coverage=1-smoothstep(-aa*.5,aa*.5,distance);
                // Expanded mesh draws a contact shadow that survives on flat white.
                float shadow=exp2(-max(distance,0)*.60)*.19*(1-coverage);
                float alpha=coverage+shadow;
                clip(alpha-.001);
                float2 uv=p.screen.xy/p.screen.w;
                float2 normal=normalize(local/max(halfSize,1)+.0001);
                float rim=exp2(-abs(distance+1.05)*1.0);
                float2 bend=normal*rim*2.2*_OisGlassPixelSize.xy*_OisGlassPixelSize.z;
                half3 source=OisSampleBackdrop(uv+bend,p.layer);
                half dark=OisGlassDark(p.area,p.shape.w,p.layer);
                half3 glass=OisGlassBody(source,p.shape.w,dark);
                float upper=saturate(dot(normal,float2(-.53,.85)));
                // Paired inner light and outer dark bevels separate either backdrop.
                float outer=exp2(-abs(distance+.25)*2.0);
                glass=lerp(glass,half3(.035,.045,.055),outer*lerp(.25,.48,upper));
                glass=lerp(glass,half3(1,1,1),rim*lerp(.16,.58,upper));
                half3 rgb=lerp(half3(.025,.035,.045),glass,coverage/max(alpha,.001));
                #ifdef UNITY_UI_CLIP_RECT
                alpha*=UnityGet2DClipping(p.world,_ClipRect);
                #endif
                return half4(rgb,alpha*p.color.a);
            }
            ENDCG
        }
    }
}
