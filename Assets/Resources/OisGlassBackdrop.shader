Shader "Hidden/OIS/Glass Backdrop"
{
    Properties { _MainTex ("Source",2D)="white" {} }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        CGINCLUDE
        #include "UnityCG.cginc"
        sampler2D _MainTex;
        float4 _MainTex_TexelSize, _OisGlassBlurStep, _OisGlassSceneRect;
        half4 _OisGlassClear;
        half4 seed(v2f_img p):SV_Target
        {
            float2 uv=(p.uv-_OisGlassSceneRect.xy)/_OisGlassSceneRect.zw;
            if(any(uv<0)||any(uv>1)) return _OisGlassClear;
            return tex2D(_MainTex,uv);
        }
        half4 blur(v2f_img p):SV_Target
        {
            float2 d=_OisGlassBlurStep.xy;
            half4 c=tex2D(_MainTex,p.uv)*.227027;
            c+=(tex2D(_MainTex,p.uv+d*1.384615)+tex2D(_MainTex,p.uv-d*1.384615))*.316216;
            c+=(tex2D(_MainTex,p.uv+d*3.230769)+tex2D(_MainTex,p.uv-d*3.230769))*.070270;
            return c;
        }
        ENDCG
        Pass { CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment seed
            ENDCG }
        Pass { CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment blur
            ENDCG }
    }
}
