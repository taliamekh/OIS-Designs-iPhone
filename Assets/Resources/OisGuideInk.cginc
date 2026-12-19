#ifndef OIS_GUIDE_INK
#define OIS_GUIDE_INK
sampler2D _OisGuideScene;
float4 _OisGuideScenePixels; // inverse full physical size, logical scale, ready
half OisGuideLuminance(float2 uv)
{
    if (_OisGuideScenePixels.w < .5) return 1;
    return dot(tex2D(_OisGuideScene, saturate(uv)).rgb, half3(.2126,.7152,.0722));
}
half3 OisGuideInk(float2 uv, float4 area)
{
    // A coherent label/segment preference suppresses fine-texture switching as it moves. Only
    // switch locally if that preference cannot achieve 4.5:1 against the actual unblurred scene.
    // The overlap .175..(.18333) lets the representative preference win where either ink is valid.
    float2 extent = area.zw * .24;
    half representative = OisGuideLuminance(area.xy) * .4;
    representative += (OisGuideLuminance(area.xy + float2(extent.x,0)) + OisGuideLuminance(area.xy - float2(extent.x,0))
                     + OisGuideLuminance(area.xy + float2(0,extent.y)) + OisGuideLuminance(area.xy - float2(0,extent.y))) * .15;
    half luminance = OisGuideLuminance(uv);
    half white = representative < .179 ? 1 : 0;
    if (luminance < .175) white = 1;
    else if (luminance > (1.05 / 4.5 - .05)) white = 0;
    return white.xxx;
}
#endif
