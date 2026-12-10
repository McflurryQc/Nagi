// GlassTone computes the 256 by 1 table using the brightest channel for dark palettes and the weighted sRGB mean
// for light palettes.
sampler2D input : register(s0);
sampler2D lift : register(s1);
float4 background : register(c0);
float lightPalette : register(c1);

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float4 color = tex2D(input, uv);
    float3 rgb = color.rgb / max(color.a, 0.0001);
    float key = lerp(max(rgb.r, max(rgb.g, rgb.b)), dot(rgb, float3(0.2126, 0.7152, 0.0722)), lightPalette);
    float amount = tex2D(lift, float2((saturate(key) * 255 + 0.5) / 256, 0.5)).r;
    color.rgb = lerp(color.rgb, background.rgb * color.a, amount);
    return color;
}
