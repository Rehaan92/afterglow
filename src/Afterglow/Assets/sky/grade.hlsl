// The colour filters of the space backgrounds. Compiled to grade.ps with: Afterglow.Checks shader grade.hlsl grade.ps
sampler2D Picture : register(s0);
float4 Look : register(c0);      // saturation, contrast, lifted blacks, share of the two colours
float4 Tint : register(c1);      // rgb, strength of the whole filter
float4 Middle : register(c2);    // rgb of the middle tones, brightness
float4 High : register(c3);      // rgb of the bright tones

float4 main(float2 at : TEXCOORD) : COLOR
{
    float4 c = tex2D(Picture, at);
    float light = dot(c.rgb, float3(0.299, 0.587, 0.114));
    float3 plain = lerp(light.xxx, c.rgb, Look.x) * Tint.rgb;
    float3 two = lerp(Middle.rgb * saturate(light * 2), High.rgb, saturate(light * 2 - 1));
    float3 made = lerp(plain, two, Look.w);
    made = (made - 0.32) * Look.y + 0.32 + Look.z * (1 - made);
    c.rgb = saturate(lerp(c.rgb, made, Tint.a) * Middle.a) * c.a;
    return c;
}
