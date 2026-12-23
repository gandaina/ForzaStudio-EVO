// The editor's viewports (EditorCanvas.cs), Direct3D 11. The colours are those of the XNA viewport it replaced (BasicEffect with its
// three lights, the sky picture mixed over by the angle), worked out for every pixel instead of every vertex and in one pass.
// Matrices are row-major, vectors on the left; colours are used as they are stored, like there.

cbuffer View : register(b0)
{
    float4x4 ViewProjection;
    float4x4 Look;              // world to camera
    float3 Eye; float DotSize;
    float3 Lamp; float Pull;    // the way the camera's own light goes; how much nearer lines, dots and faces are drawn
    float2 Screen; float2 Unused;
};

cbuffer Mesh : register(b1)
{
    float4x4 World;
    float4 Diffuse;             // a: opacity
    float4 Emissive;            // a: has a picture
    float4 Specular;            // a: power
    float4 Extra;               // reflection, -, -, -
};

Texture2D Colour : register(t0);
Texture2D Sky : register(t1);
SamplerState Fine : register(s0);       // anisotropic, repeated
SamplerState Held : register(s1);       // linear, held at the border

struct MeshIn { float3 Position : POSITION; float3 Normal : NORMAL; float2 Uv : TEXCOORD0; };
struct MeshOut { float4 Clip : SV_Position; float3 Position : TEXCOORD0; float3 Normal : TEXCOORD1; float2 Uv : TEXCOORD2; };

MeshOut MeshVS(MeshIn v)
{
    MeshOut o;
    float4 p = mul(float4(v.Position, 1), World);
    o.Position = p.xyz;
    o.Clip = mul(p, ViewProjection);
    o.Clip.z -= Pull * o.Clip.w;
    o.Normal = mul(v.Normal, (float3x3) World);
    o.Uv = v.Uv;
    return o;
}

static const float3 Way[2] = { float3(0, -1, 0), float3(0.4545195, -0.7660444, 0.4545195) };
static const float3 Lights[2] = { float3(1, 1, 1), float3(0.3231373, 0.3607844, 0.3937255) };
static const float3 Shines[2] = { float3(0.6, 0.6, 0.6), float3(0.3231373, 0.3607844, 0.3937255) };

void Light(float3 way, float3 light, float3 shine, float3 n, float3 view, inout float3 diffuse, inout float3 specular)
{
    float facing = dot(-way, n);
    if (facing > 0)
    {
        diffuse += light * facing;
        specular += shine * pow(max(dot(normalize(view - way), n), 1e-5), Specular.a);
    }
}

// The colour comes out multiplied by its opacity already: what is behind takes 1 - a.
float4 MeshPS(MeshOut v) : SV_Target
{
    float3 n = normalize(v.Normal), view = normalize(Eye - v.Position);
    float3 diffuse = float3(0.05333332, 0.09882354, 0.1819608), specular = 0;
    Light(Lamp, 1, 0.6, n, view, diffuse, specular);
    Light(Way[0], Lights[0], Shines[0], n, view, diffuse, specular);
    Light(Way[1], Lights[1], Shines[1], n, view, diffuse, specular);
    float3 colour = saturate(diffuse * Diffuse.rgb + Emissive.rgb);
    if (Emissive.a > 0.5)
    {
        colour *= Colour.Sample(Fine, v.Uv).rgb;
    }
    colour = saturate(colour + saturate(specular * Specular.rgb));
    float a = Diffuse.a, s = 0;
    float3 sky = 0;
    if (Extra.x > 0)
    {
        float3 e = normalize(mul(float4(v.Position, 1), Look).xyz), m = normalize(mul(n, (float3x3) Look)), r = reflect(e, m);
        float f = 1 - saturate(dot(m, -e));
        s = saturate(Extra.x * (0.2 + 0.8 * f * f * f));
        float k = 2 * sqrt(r.x * r.x + r.y * r.y + (r.z + 1) * (r.z + 1));
        sky = Sky.SampleLevel(Held, float2(r.x / k + 0.5, 0.5 - r.y / k), 0).rgb;
    }
    return float4(colour * a * (1 - s) + sky * s, 1 - (1 - a) * (1 - s));
}

struct PlainOut { float4 Clip : SV_Position; float4 Colour : COLOR0; };

PlainOut Plain(float3 p, float4 c)
{
    PlainOut o;
    o.Clip = mul(float4(p, 1), ViewProjection);
    o.Clip.z -= Pull * o.Clip.w;
    o.Colour = float4(c.rgb * c.a, c.a);
    return o;
}

PlainOut LineVS(float3 p : POSITION, float4 c : COLOR0)
{
    return Plain(p, c);
}

// A square of DotSize pixels round each point.
PlainOut DotVS(float3 p : POSITION, float4 c : COLOR0, uint corner : SV_VertexID)
{
    PlainOut o = Plain(p, c);
    o.Clip.xy += (float2(corner & 1, corner >> 1) * 2 - 1) * DotSize / Screen * o.Clip.w;
    return o;
}

float4 PlainPS(PlainOut v) : SV_Target
{
    return v.Colour;
}
