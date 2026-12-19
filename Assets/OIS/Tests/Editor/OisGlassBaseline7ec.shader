Shader "Hidden/OIS/Tests/Glass Baseline 7ec"
{
    Properties { _OisViewport ("Camera viewport", Vector) = (0, 0, 1, 1) }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _CameraOpaqueTexture;
            float4 _CameraOpaqueTexture_TexelSize;
            float4 _OisViewport;

            struct Vertex
            {
                float4 position : POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
                float4 shape : TEXCOORD1;
            };

            struct Pixel
            {
                float4 position : SV_POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
                float4 shape : TEXCOORD1;
                float4 screen : TEXCOORD2;
            };

            Pixel vert(Vertex vertex)
            {
                Pixel result;
                result.position = UnityObjectToClipPos(vertex.position);
                result.color = vertex.color;
                result.uv = vertex.uv;
                result.shape = vertex.shape;
                result.screen = ComputeScreenPos(result.position);
                return result;
            }

            fixed4 frag(Pixel pixel) : SV_Target
            {
                float2 localPosition = (pixel.uv - .5) * pixel.shape.xy;
                float2 halfSize = pixel.shape.xy * .5;
                float radius = min(pixel.shape.z, min(halfSize.x, halfSize.y));
                float2 corner = abs(localPosition) - halfSize + radius + .75;
                float distance = length(max(corner, 0)) + min(max(corner.x, corner.y), 0) - radius;
                float coverage = 1 - smoothstep(-.65, .65, distance);
                clip(coverage - .001);

                float2 normal = normalize(localPosition / max(halfSize, 1) + float2(.0001, .0001));
                float rim = exp2(-abs(distance + 1) * .92);
                float2 pixelSize = abs(_CameraOpaqueTexture_TexelSize.xy);
                float2 uv = (pixel.screen.xy / pixel.screen.w - _OisViewport.xy) / _OisViewport.zw;
                uv = saturate(uv + normal * rim * 4.5 * pixelSize);
                float blur = lerp(1.25, 15.0, pixel.shape.w * pixel.shape.w);
                float2 stepX = float2(pixelSize.x * blur, 0);
                float2 stepY = float2(0, pixelSize.y * blur);
                half3 glass = tex2D(_CameraOpaqueTexture, uv).rgb * .40;
                glass += (tex2D(_CameraOpaqueTexture, uv + stepX).rgb +
                          tex2D(_CameraOpaqueTexture, uv - stepX).rgb +
                          tex2D(_CameraOpaqueTexture, uv + stepY).rgb +
                          tex2D(_CameraOpaqueTexture, uv - stepY).rgb) * .15;
                glass = lerp(glass, half3(1.0, .95, .87), pixel.shape.w);
                float highlight = saturate(dot(normal, float2(-.53, .85)));
                glass = lerp(glass, half3(1, 1, 1), rim * lerp(.14, .6, highlight));
                return fixed4(glass, coverage * pixel.color.a * .96);
            }
            ENDCG
        }
    }
}
