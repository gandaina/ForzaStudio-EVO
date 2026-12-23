// GameRenderer.Cutout.cs: the samples of a picture with a transparent background, toned, averaged and made smaller in one go.
cbuffer Frame : register(b0) { float4x4 A, B, C; float3 Eye; float Exposure; };     // the beginning of GameView.hlsl's
Texture2DMS<float4> Samples : register(t9);

float3 Film(float3 c)       // GameView.hlsl's
{
    c *= Exposure;
    float low = min(c.r, min(c.g, c.b));
    c -= (low < 0.08) ? low - 6.25 * low * low : 0.04;
    float peak = max(c.r, max(c.g, c.b));
    const float start = 0.76;
    if (peak > start)
    {
        float room = 1 - start, pressed = 1 - room * room / (peak + room - start);
        c *= pressed / peak;
        c = lerp(c, pressed, 1 - 1 / (0.15 * (peak - pressed) + 1));
    }
    return c;
}

float4 CutoutPS(float4 clip : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    uint width, height, count;
    Samples.GetDimensions(width, height, count);
    const uint over = 2;        // GameRenderer.CutoutOver
    float4 sum = 0;
    [loop] for (uint i = 0; i < over * over * count; i++)
    {
        float4 c = Samples.Load(int2(clip.xy) * over + int2((i / count) % over, i / count / over), i % count);
        sum += (c.a > 0) ? float4(Film(max(c.rgb, 0)), 1) : 0;
    }
    float3 s = saturate(sum.rgb / max(sum.a, 1));
    s = (s <= 0.0031308) ? s * 12.92 : 1.055 * pow(s, 1 / 2.4) - 0.055;
    return float4(s, sum.a / (over * over * count));
}
