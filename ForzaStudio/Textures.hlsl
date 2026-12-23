// The game's texture files made into pictures by the graphics card (GameRenderer.Textures.cs). Nothing is decoded by the processor.

cbuffer Layout : register(b0)
{
    uint Start;             // byte of the level's first block in the file
    uint Pitch;             // blocks in a row of the storage
    uint BytesLog;          // of a block: 2, 3, 4
    uint Endian;            // 1 = 8 in 16, 2 = 8 in 32, 3 = 16 in 32
    uint2 Shift;            // where the level begins in the storage, blocks
    uint Tiled;
    uint RowBytes;          // of a level that is not tiled
    uint Kind;              // 0 = colour as it is, 1 = DXN (X and Y alone), 2 = DXT5A (one channel)
    float Opacity;          // < 0 = the picture's own
    float2 Unused;
};

ByteAddressBuffer File : register(t0);
Texture2D Blocks : register(t1);

struct FullOut { float4 Clip : SV_Position; float2 Uv : TEXCOORD0; };

// XenosTiling.Tiled2D
uint Address(uint2 at)
{
    at += Shift;
    if (!Tiled)
    {
        return Start + (at.y * RowBytes) + (at.x << BytesLog);
    }
    uint outer = (((at.y >> 5) * (Pitch >> 5)) + (at.x >> 5)) << 6;
    uint inner = (((at.y >> 1) & 7) << 3) | (at.x & 7);
    uint bytes = (outer | inner) << BytesLog;
    uint bank = (at.y >> 4) & 1, pipe = ((at.x >> 3) & 3) ^ (((at.y >> 3) & 1) << 1);
    return Start + (((at.y & 1) << 4) | (pipe << 6) | (bank << 11) | (bytes & 0xF) | (((bytes >> 4) & 1) << 5) | (((bytes >> 5) & 7) << 8) | ((bytes >> 8) << 12));
}

uint4 Swap(uint4 w)
{
    if (Endian == 1 || Endian == 2)
    {
        w = ((w & 0x00FF00FF) << 8) | ((w >> 8) & 0x00FF00FF);
    }
    return (Endian >= 2) ? ((w << 16) | (w >> 16)) : w;
}

// One texel = one block of 8 or 16 bytes, in rows and in the PC's byte order: copied as it is into a BC texture.
uint4 WordsPS(FullOut v) : SV_Target
{
    uint at = Address((uint2) v.Clip.xy);
    return Swap((BytesLog == 4) ? File.Load4(at) : uint4(File.Load2(at), 0, 0));
}

float4 Finished(float4 c)
{
    c = (Kind == 1) ? float4(c.rg, 0, 1) : (Kind == 2) ? float4(c.rrr, 1) : c;
    return float4(c.rgb, (Opacity >= 0) ? Opacity : c.a);
}

// The card's own decoder, texel for texel.
float4 TexelPS(FullOut v) : SV_Target
{
    return Finished(Blocks.Load(int3(v.Clip.xy, 0)));
}

float4 Bytes(FullOut v)
{
    uint w = Swap(File.Load(Address((uint2) v.Clip.xy))).x;
    return float4((w >> 16) & 255, (w >> 8) & 255, w & 255, w >> 24) / 255;        // B G R A in memory
}

// Pictures that are not compressed.
float4 PlainTexelPS(FullOut v) : SV_Target
{
    return Finished(Bytes(v));
}

// LogLuv, the photographs of FM4's home screens, as HS_SKY_DIFF_HDRI's pixel shader reads it.
float4 LogLuvPS(FullOut v) : SV_Target
{
    float4 c = Bytes(v);        // r = Le, g = v, b = u, a = Le's fraction
    float light = exp2((round(c.r * 255) - 127) / 2) * exp2(c.a / 2);
    float sum = light / max(1.0 / 255, c.g), x = c.b * sum;
    float3 colour = float3((6.0014 * x) - (1.3320 * light) + (0.3008 * sum), (-2.7008 * x) + (3.1029 * light) - (1.0882 * sum), (-1.7996 * x) - (5.7721 * light) + (5.6268 * sum));
    return float4(clamp(colour, 0, 65000), 1);
}
