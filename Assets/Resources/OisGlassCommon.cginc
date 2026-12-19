#ifndef OIS_GLASS_COMMON
#define OIS_GLASS_COMMON
sampler2D _OisGlassBackdrop0, _OisGlassBackdrop1, _OisGlassBackdrop2, _OisGlassBackdrop3;
float4 _OisGlassPixelSize; // inverse output pixels, physical pixels per logical UI point, ready
#if defined(OIS_GLASS_VERTEX_SAMPLING)
    // Optional vertex callers have no implicit UV derivatives. These already-blurred targets have only mip0.
    #define OIS_GLASS_SAMPLE(texture, uv) tex2Dlod(texture, float4(uv, 0, 0))
#else
    #define OIS_GLASS_SAMPLE(texture, uv) tex2D(texture, uv)
#endif
half3 OisSampleBackdrop(float2 uv, float layer)
{
    uv=saturate(uv);
    half3 sampled=half3(.94,.94,.94);
    if (_OisGlassPixelSize.w>=.5)
    {
        if (layer<.5) sampled=OIS_GLASS_SAMPLE(_OisGlassBackdrop0,uv).rgb;
        else if (layer<1.5) sampled=OIS_GLASS_SAMPLE(_OisGlassBackdrop1,uv).rgb;
        else if (layer<2.5) sampled=OIS_GLASS_SAMPLE(_OisGlassBackdrop2,uv).rgb;
        else sampled=OIS_GLASS_SAMPLE(_OisGlassBackdrop3,uv).rgb;
    }
    return sampled;
}
#undef OIS_GLASS_SAMPLE
half OisGlassDark(float4 area, half density, float layer)
{
    float2 extent=area.zw*.32;
    half3 average=OisSampleBackdrop(area.xy,layer)*.4;
    average+=(OisSampleBackdrop(area.xy+float2(extent.x,0),layer)+OisSampleBackdrop(area.xy-float2(extent.x,0),layer)
             +OisSampleBackdrop(area.xy+float2(0,extent.y),layer)+OisSampleBackdrop(area.xy-float2(0,extent.y),layer))*.15;
    // Dense reading surfaces stay light; clear floating controls can adopt a dark material.
    half dark=0;
    if (dot(average,half3(.2126,.7152,.0722))<.22 && density<.48) dark=1;
    return dark;
}
half3 OisGlassBody(half3 source, half density, half dark)
{
    half luma=dot(source,half3(.2126,.7152,.0722));
    source=lerp(source,luma.xxx,.20+density*.16);
    half3 veil=lerp(half3(1,1,1),half3(.065,.065,.065),dark);
    half strength=lerp(.26,.62,saturate(density));
    half3 body=lerp(source,veil,strength);
    half luminance=dot(body,half3(.2126,.7152,.0722));
    // Tonal compression keeps either ink readable even when a detailed backdrop crosses the plate.
    half correction=dark ? saturate((luminance-.14)/max(luminance-.065,.001))
                         : saturate((.32-luminance)/max(.965-luminance,.001));
    return lerp(body,veil,correction);
}
half3 OisGlassInk(float4 area,half density,float layer)
{
    return lerp(half3(.024,.024,.024),half3(.98,.98,.98),OisGlassDark(area,density,layer));
}
half3 OisGlassInkOverFill(float4 area,half density,float layer,half4 fill)
{
    // Keep each sampled decision initialized and evaluated once, avoiding FXC X4000 from the former
    // nested conditional sampling expression. TMP now evaluates this decision in its fragment stage.
    half dark=OisGlassDark(area,density,layer);
    half3 ink=lerp(half3(.024,.024,.024),half3(.98,.98,.98),dark);
    if (fill.a>=.001)
    {
        half3 source=OisSampleBackdrop(area.xy,layer);
        half3 body=OisGlassBody(source,density,dark);
        half3 background=lerp(body,fill.rgb,fill.a);
        half white=0;
        if (dot(background,half3(.2126,.7152,.0722))<.179) white=1;
        ink=lerp(half3(.024,.024,.024),half3(.98,.98,.98),white);
    }
    return ink;
}
#endif
