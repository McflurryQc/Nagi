// Leans each pixel toward the palette's background by the amount its brightest channel (darkest, on a light palette)
// needs for text through glass to keep 4.5:1. The amounts are a 256 by 1 table that GlassTone computes.
sampler2D input : register(s0);
sampler2D lift : register(s1);
float4 background : register(c0);
float lightPalette : register(c1);

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float4 color = tex2D(input, uv);
    float3 rgb = color.rgb / max(color.a, 0.0001);
    float key = lerp(max(rgb.r, max(rgb.g, rgb.b)), min(rgb.r, min(rgb.g, rgb.b)), lightPalette);
    float amount = tex2D(lift, float2((saturate(key) * 255 + 0.5) / 256, 0.5)).r;
    color.rgb = lerp(color.rgb, background.rgb * color.a, amount);
    return color;
}
