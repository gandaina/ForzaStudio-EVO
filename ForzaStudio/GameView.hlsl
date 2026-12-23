// The Game view's shaders (GameRenderer.cs), Direct3D 11, shader model 5. Light is linear and scaled so that a white matt sheet on
// the ground receives 1; the screen's tone is made at the end (Resolve, Show). Matrices are row-major, vectors on the left.

cbuffer Frame : register(b0)
{
    float4x4 ViewProjection, InverseViewProjection, LampMatrix;
    float3 Eye; float Exposure;
    float3 SunDirection; float PanoramaWidth;       // towards the sun
    float3 SunLight; float PanoramaEncoded;         // irradiance / pi; 1 = the panorama is a packed photograph
    float3 Capture; float Radius;                   // where the panorama was taken from, how far its walls stand
    float Ground, Turn, FloorRough, FloorMirror;    // Turn: of the panorama, in turns
    float2 FloorMiddle; float FloorHalf; float Noise;
    float2 Size; float HasBackdrop; float Blur;
    float4 Harmonics[9];
    float4 Directions[128];                         // where the ground's light comes from, for the car's soft shadow
    float4 Laid;                                    // the ground's own picture: 1 / its side in metres, how much of it, its relief, how far it reaches
    float4 Walls;                                   // a photograph's model, metres from where it was taken: left, right, front, back (a road: its edges, the rise of the land beyond them)
    float4 Roof;                                    // a room: height of the side walls, of the arch over them, -; 0 = a ball, 1 = a room, 2 = a road
    float4 LampAt[4];                               // the lamps that are on: where, how narrow their cone is (0 = half a ball)
    float4 LampWay[4];                              // ... where they point, how strong they are
    float4 LampLight[4];                            // ... their colour
};

cbuffer Item : register(b1)
{
    float4x4 World;
    float3 Paint; float HasPaint;
    float3 Tint; float Glow;
    float4 Surface;     // roughness, metal, coat, coat seen straight on
    float4 Uv;          // scale, colour on UV2, normal map on UV2, bump
    float4 Has;         // colour, normal, flakes, alpha is opacity
    float4 Glass;       // opacity, most opacity, filter, alpha from the normal map
    float4 TwoTone, MetalTone, ToneShape;
    float4 Extra;       // 1 carbon, 2 suede, 3 red lens, 4 caliper; light, dark; repeats of the normal map
    float4 Second;      // the carbon's second colour, mip bias of the normal map
    float4 Base;        // reflection of the material seen straight on, scale of what it mirrors, -, -
    float4 Emit;        // a lamp that is on
};

Texture2D ColourMap : register(t0);
Texture2D NormalMap : register(t1);
TextureCube Mirrored : register(t2);        // the light round the car, rougher level after level
Texture2D Panorama : register(t3);
Texture2D Backdrop : register(t4);          // what the camera sees of a studio: the panorama without its lamps
Texture2D SunMap : register(t5);
Texture2D FloorMap : register(t6);          // how much of the ambient light the car hides from the ground
Texture2D MirrorMap : register(t7);         // the car upside down
Texture2D MirrorHeight : register(t8);
Texture2DMS<float4> Samples : register(t9);
Texture2D Picture : register(t10);
TextureCube Light : register(t11);
Texture2D ToneMap : register(t12);          // the second picture of a home screen's piece; the ground's own
Texture2D LightMap : register(t13);         // ... its lightmap; the ground's relief
Texture2D ExtraMap : register(t14);         // ... its shade, or how two grounds share it
SamplerState Fine : register(s0);           // anisotropic, repeated
SamplerState Smooth : register(s1);         // linear, held at the border
SamplerState Round : register(s2);          // linear, repeated across, held up and down
SamplerComparisonState Compare : register(s3);

static const float Pi = 3.14159265;
static const float MirroredLevels = 7;

// ---- light from a direction ----

float2 PanoramaUv(float3 d)
{
    return float2(atan2(d.x, -d.z) / (2 * Pi) + Turn, acos(clamp(d.y, -1, 1)) / Pi);
}

float3 Unpack(float3 t)
{
    t = pow(saturate(t), 2.2);
    return t / max(1 - t, 0.004);
}

// spread: how many radians one pixel sees.
float3 FromPanorama(float3 d, float spread)
{
    float level = log2(max(spread * PanoramaWidth / (2 * Pi), 1));
    float3 c = Panorama.SampleLevel(Round, PanoramaUv(d), level).rgb;
    return (PanoramaEncoded > 0.5) ? Unpack(c) : c;
}

// As FM4's home screens do it, the photograph lies on a simple model of the place, so that walls stand and edges stay straight when
// the eye moves. The direction in which the panorama shows what a ray from here meets.
float3 Meet(float3 from, float3 d, out float3 hit, out bool onGround)
{
    float3 o = from - Capture;
    float far, down = (d.y < -1e-4 && from.y > Ground) ? (Ground - from.y) / d.y : 1e6;
    if (Roof.w > 0.5 && Roof.w < 1.5)
    {
        float side = ((d.x > 0) ? Walls.y - o.x : -Walls.x - o.x) / ((abs(d.x) < 1e-5) ? 1e-5 : d.x);
        float end = ((d.z > 0) ? Walls.w - o.z : -Walls.z - o.z) / ((abs(d.z) < 1e-5) ? 1e-5 : d.z);
        far = min(abs(side), abs(end));
        // The roof: an arch from one side wall to the other.
        float middle = (Walls.y - Walls.x) * 0.5, bend = Roof.y / pow((Walls.x + Walls.y) * 0.5, 2), x = o.x - middle;
        float a = bend * d.x * d.x, b = d.y + 2 * bend * d.x * x, c = from.y - Ground - Roof.x - Roof.y + bend * x * x;
        float root = b + sqrt(max(b * b - 4 * a * c, 0));
        far = (root > 1e-5 && c < 0) ? min(far, -2 * c / root) : far;
    }
    else
    {
        float b = dot(o, d), c = dot(o, o) - Radius * Radius;
        far = -b + sqrt(max(b * b - c, 0));
    }
    onGround = down < far;
    far = min(far, down);
    if (Roof.w > 1.5)
    {
        // The land rises from the edges of the road.
        float high = from.y - Ground;
        float r = (Walls.w * d.x - d.y > 1e-6) ? (high - Walls.w * (o.x - Walls.y)) / (Walls.w * d.x - d.y) : 1e6;
        float l = (-Walls.z * d.x - d.y > 1e-6) ? (high + Walls.z * (o.x + Walls.x)) / (-Walls.z * d.x - d.y) : 1e6;
        r = (r > 0 && o.x + d.x * r > Walls.y) ? r : 1e6;
        l = (l > 0 && o.x + d.x * l < -Walls.x) ? l : 1e6;
        float land = min(r, l);
        onGround = onGround && land > far;
        far = min(far, land);
    }
    hit = from + d * far;
    return normalize(hit - Capture);
}

float3 Ambient(float3 n)
{
    return max(0, Harmonics[0].rgb + Harmonics[1].rgb * n.y + Harmonics[2].rgb * n.z + Harmonics[3].rgb * n.x + Harmonics[4].rgb * n.x * n.y + Harmonics[5].rgb * n.y * n.z
        + Harmonics[6].rgb * (3 * n.z * n.z - 1) + Harmonics[7].rgb * n.x * n.z + Harmonics[8].rgb * (n.x * n.x - n.y * n.y));
}

static const float2 Disc[16] = {
    float2(-0.942, -0.399), float2(0.946, -0.769), float2(-0.094, -0.929), float2(0.345, 0.294), float2(-0.916, 0.458), float2(-0.815, -0.879),
    float2(-0.383, 0.277), float2(0.975, 0.756), float2(0.443, -0.975), float2(0.537, -0.474), float2(-0.265, -0.419), float2(0.792, 0.191),
    float2(-0.242, 0.997), float2(-0.814, 0.914), float2(0.200, 0.786), float2(0.143, -0.141) };

// A different angle in every pixel and every frame: the still picture averages them out.
float Angle(float2 pixel)
{
    return 2 * Pi * frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))) + Noise);
}

float SunShadow(float3 position, float slope, float2 pixel)
{
    if (dot(SunLight, 1) <= 0)
    {
        return 0;
    }
    float4 p = mul(float4(position, 1), LampMatrix);
    float2 at = p.xy * float2(0.5, -0.5) + 0.5;
    if (any(at < 0) || any(at > 1))
    {
        return 1;
    }
    float s, c, lit = 0;
    sincos(Angle(pixel), s, c);
    [loop] for (int i = 0; i < 16; i++)
    {
        float2 o = float2(Disc[i].x * c - Disc[i].y * s, Disc[i].x * s + Disc[i].y * c) * 0.0011;
        lit += SunMap.SampleCmpLevelZero(Compare, at + o, p.z - 0.0008 - 0.003 * slope);
    }
    return lit / 16;
}

// How much light the car leaves to a point of the ground, 1 = all of it.
float GroundLight(float2 at, float2 pixel)
{
    float2 uv = (at - FloorMiddle) / (2 * FloorHalf) + 0.5;
    float2 edge = saturate((0.5 - abs(uv - 0.5)) * 12);
    float sky = 1 - saturate(FloorMap.SampleLevel(Smooth, uv, 0).r) * edge.x * edge.y;
    float sun = Harmonics[0].w;      // its share of the light on the ground
    return (sun > 0) ? sky * saturate(1 - sun) + min(sun, 1) * SunShadow(float3(at.x, Ground, at.y), 0, pixel) : sky;
}

// What a surface at `from` mirrors in direction d. The ground under and beside the car is in its shade.
float3 Mirror(float3 from, float3 d, float rough, float spread, float2 pixel)
{
    float3 hit;
    bool onGround;
    float3 seen = Meet(from, d, hit, onGround);
    float3 light;
    if (rough < 0.15)
    {
        light = FromPanorama(seen, max(spread, rough * rough * 1.5));
    }
    else
    {
        light = Mirrored.SampleLevel(Smooth, seen, rough * (MirroredLevels - 1)).rgb;
    }
    if (onGround)
    {
        light *= lerp(1, GroundLight(hit.xz, pixel), saturate(-d.y * 6) * saturate(1.3 - rough));
    }
    return light;
}

// ---- the car ----

struct CarIn { float3 Position : POSITION; float3 Normal : NORMAL; float2 Uv0 : TEXCOORD0; float2 Uv1 : TEXCOORD1; float4 Baked : TEXCOORD2; };
struct CarOut { float4 Clip : SV_Position; float4 Uvs : TEXCOORD0; float3 Position : TEXCOORD1; float3 Normal : TEXCOORD2; float4 Baked : TEXCOORD3; };

CarOut CarVS(CarIn v)
{
    CarOut o;
    float4 p = mul(float4(v.Position, 1), World);
    o.Position = p.xyz;
    o.Clip = mul(p, ViewProjection);
    o.Normal = mul(v.Normal, (float3x3) World);
    o.Uvs = float4(v.Uv0, v.Uv1);
    o.Baked = float4(v.Baked.x, mul(v.Baked.yzw, (float3x3) World));
    return o;
}

struct Shaded { float3 Colour; float3 Through; float Alpha; };

float3 SunShine(float3 n, float3 view, float a2, float3 f0)
{
    float3 h = normalize(view + SunDirection);
    float nl = saturate(dot(n, SunDirection)), nv = saturate(dot(n, view)) + 1e-4, nh = saturate(dot(n, h)), vh = saturate(dot(view, h));
    float d = (nh * a2 - nh) * nh + 1;
    float v = 0.5 / (nl * sqrt(nv * nv * (1 - a2) + a2) + nv * sqrt(nl * nl * (1 - a2) + a2) + 1e-5);
    float3 f = f0 + (1 - f0) * pow(1 - vh, 5);
    return min(a2 / (d * d) * v, 400) * f * nl * SunLight;      // the light is irradiance / pi already
}

// Karis' fit of the split sum.
float2 Share(float rough, float nv)
{
    float4 r = rough * float4(-1, -0.0275, -0.572, 0.022) + float4(1, 0.0425, 1.04, -0.04);
    float a = min(r.x * r.x, exp2(-9.28 * nv)) * r.x + r.y;
    return float2(-1.04, 1.04) * a + r.zw;
}

Shaded Shade(CarOut v, bool glass)
{
    Shaded result;
    result.Through = 0;
    result.Alpha = 1;
    float3 view = normalize(Eye - v.Position);
    float3 n = normalize(v.Normal), flat = n;
    float2 uvColour = ((Uv.y > 0.5) ? v.Uvs.zw : v.Uvs.xy) * Uv.x;
    float2 uvNormal = ((Uv.z > 0.5) ? v.Uvs.zw : v.Uvs.xy) * Extra.w;
    float3 across = 0, along = 0;
    float4 relief = NormalMap.SampleBias(Fine, uvNormal, Second.w);
    if (Has.y > 0.5)
    {
        // The tangent frame from the screen's derivatives of position and UV.
        float3 dpx = ddx(v.Position), dpy = ddy(v.Position);
        float2 dux = ddx(uvNormal), duy = ddy(uvNormal);
        float3 a = cross(dpy, n), b = cross(n, dpx);
        float3 t = a * dux.x + b * duy.x, u = a * dux.y + b * duy.y;
        float size = max(dot(t, t), dot(u, u));
        if (size > 1e-20)
        {
            // As the game does it: the height from the map, the slope times the strength.
            float2 bump = relief.rg * 2 - 1;
            float k = rsqrt(size), up = sqrt(saturate(1 - dot(bump, bump)));
            across = t * k;
            along = u * k;
            n = normalize(across * bump.x * Uv.w + along * bump.y * Uv.w + n * max(up, 0.05));
        }
    }
    // A vertex normal may lean away from the eye at the car's outline: it would mirror the inside.
    float turned = dot(n, view);
    n = (turned < 0.02) ? normalize(n + view * (0.02 - turned)) : n;
    float4 texel = ColourMap.Sample(Fine, uvColour);
    float3 albedo = lerp(Tint, texel.rgb * Tint, Has.x);
    if (Extra.x > 0.5 && Extra.x < 1.5)
    {
        float3 thread = (texel.a > 0.5) ? along : across;
        albedo = lerp(Tint, Second.rgb, dot(view, thread) * 0.5 + 0.5);
    }
    if (Extra.x > 1.5 && Extra.x < 2.5)
    {
        albedo *= lerp(Extra.y, Extra.z, relief.b);
    }
    if (Extra.x > 3.5)
    {
        albedo *= lerp(Second.rgb, 1, texel.a);
    }
    float rough = Surface.x, metal = Surface.y, coat = Surface.z;
    float front = saturate(dot(n, view));
    if (HasPaint > 0.5)
    {
        // body's pixel shader: the two other tones by the angle, then the texture where its alpha says so.
        float bare = texel.a * Has.x;
        float3 paint = lerp(Paint, TwoTone.rgb, saturate(TwoTone.w * pow(saturate(front + ToneShape.y), ToneShape.x)));
        paint = lerp(paint, MetalTone.rgb, saturate(MetalTone.w * pow(saturate(front + ToneShape.w), ToneShape.z)));
        albedo = lerp(paint, texel.rgb, bare) * Tint;
        metal = Has.z * (1 - bare);
        coat *= lerp(1, 0.6, bare);
    }
    if (Has.w > 0.5 && !glass)
    {
        result.Alpha = texel.a;
    }
    if (Glass.w > 0.5)
    {
        result.Alpha = relief.a;
    }

    // Baked light of the vertex: a level and a direction (the game's SH0).
    float open = saturate(v.Baked.x * 1.22);
    float ao = lerp(0.10, 1, open * lerp(open, 1, 0.5));
    float3 mirrored = reflect(-view, n);
    float seen = saturate((v.Baked.x + dot(v.Baked.yzw, mirrored)) * 1.15 + 0.12);

    // A bent surface smaller than a pixel: rougher, or it glitters.
    float3 bx = ddx(n), by = ddy(n);
    float a1 = rough * rough;
    float a2 = saturate(a1 * a1 + min(0.5 * (dot(bx, bx) + dot(by, by)), 0.18));
    float wide = sqrt(sqrt(a2));
    float shadow = SunShadow(v.Position, 1 - saturate(dot(flat, SunDirection)), v.Clip.xy) * saturate(dot(flat, SunDirection) * 8);
    float lit = saturate(dot(n, SunDirection)) * shadow;
    float3 diffuse = albedo * (1 - metal) * (Ambient(n) * ao + SunLight * lit);

    float fresnel = pow(1 - front, 5);
    float spread = max(length(ddx(mirrored)), length(ddy(mirrored)));
    if (glass)
    {
        // Glass takes a little of what is behind it and gives what it mirrors; nothing of its own but dirt and prints.
        float f = (Surface.w + (1 - Surface.w) * fresnel) * coat;
        float alpha = (Has.w > 0.5) ? max(texel.a, Glass.x) : Glass.x;
        alpha = min(alpha, Glass.y);
        float3 hue = Tint / max(max(Tint.r, max(Tint.g, Tint.b)), 0.001);
        float3 clear = lerp(1, hue, 0.12) * (1 - alpha);
        float3 own = 0;
        if (Has.w > 0.5)
        {
            // The picture, as dense as its alpha: lit, and of metal on a rim that turns.
            own = texel.rgb * Tint * texel.a * (1 - metal) * (Ambient(n) * ao + SunLight * lit);
            own += Mirror(v.Position, mirrored, wide, spread, v.Clip.xy) * saturate(texel.rgb * Tint) * (texel.a * metal * seen);
        }
        if (Glass.z > 0.5)
        {
            // A coloured lens: what is behind times its picture.
            clear = (Extra.x > 2.5 && Extra.x < 3.5) ? pow(saturate(float3(lerp(Extra.z, Extra.y, texel.r), texel.gb)), 2.2) : saturate(texel.rgb + Tint);
            own = clear * 0.22 * (Ambient(n) * ao + SunLight * lit);       // what the lens itself sends back
        }
        result.Through = clear * (1 - f);
        result.Colour = own + (Mirror(v.Position, mirrored, 0.02, spread, v.Clip.xy) * seen * f) + SunShine(n, view, 4e-6, Surface.w) * shadow * coat;
        return result;
    }
    float3 f0 = lerp(Base.x, albedo, metal);
    float2 share = Share(wide, front);
    float3 shine = Mirror(v.Position, mirrored, wide, spread, v.Clip.xy) * (f0 * share.x + share.y * saturate(Base.x * 25)) * seen * Base.y;
    shine += SunShine(n, view, max(a2, 1e-5), f0) * shadow;
    float3 colour = diffuse + shine;
    if (coat > 0)
    {
        // The lacquer is flat over the carbon's threads.
        float3 lacquer = (Extra.x > 0.5 && Extra.x < 1.5) ? flat : n;
        float f = (Surface.w + (1 - Surface.w) * pow(1 - saturate(dot(lacquer, view)), 5)) * coat;
        colour = colour * (1 - f) + Mirror(v.Position, reflect(-view, lacquer), 0.03, spread, v.Clip.xy) * seen * f * Base.y + SunShine(lacquer, view, 4e-6 + min(dot(bx, bx) + dot(by, by), 0.05) * 0.1, Surface.w) * shadow * coat;
    }
    result.Colour = colour + albedo * Glow + Emit.rgb * lerp(0.35, texel.rgb, Has.x);
    return result;
}

float4 CarPS(CarOut v) : SV_Target
{
    Shaded s = Shade(v, false);
    return float4(s.Colour, 1);
}

// Grilles, badges, stitching: the edge of the hole is shared out among the samples of the pixel.
float4 CutPS(CarOut v) : SV_Target
{
    Shaded s = Shade(v, false);
    float alpha = saturate((s.Alpha - 0.4) / max(fwidth(s.Alpha), 0.001) + 0.5);
    clip(alpha - 0.01);
    return float4(s.Colour, alpha);
}

struct GlassOut { float4 Colour : SV_Target0; float4 Through : SV_Target1; };
GlassOut GlassPS(CarOut v)
{
    Shaded s = Shade(v, true);
    GlassOut o;
    o.Colour = float4(s.Colour, 1);
    o.Through = float4(s.Through, 1);
    return o;
}

// The car upside down, for the onGround: what it shows and how high over the ground it is.
struct MirrorOut { float4 Colour : SV_Target0; float Height : SV_Target1; };
MirrorOut MirrorPS(CarOut v)
{
    Shaded s = Shade(v, false);
    clip(s.Alpha - 0.4);
    clip(v.Position.y - Ground);
    MirrorOut o;
    o.Colour = float4(s.Colour, 1);
    o.Height = v.Position.y - Ground;
    return o;
}

// ---- shadows ----

float4 SunVS(float3 p : POSITION) : SV_Position
{
    return mul(float4(p, 1), LampMatrix);
}

struct CastOut { float4 Clip : SV_Position; };

// The car laid on the ground along one of the directions light comes from. Each direction is nearer than the one before: a texel
// takes it once, however many triangles cover it.
CastOut CastVS(float3 p : POSITION, uint i : SV_InstanceID)
{
    CastOut o;
    float4 d = Directions[i];
    float height = max(p.y - Ground, 0);
    float2 at = (p.xz - d.xz * (height / d.y) - FloorMiddle) / FloorHalf;
    o.Clip = float4(at.x, -at.y, d.w, 1);
    return o;
}
float4 CastPS() : SV_Target
{
    return Blur;        // 1 / directions
}

// ---- pictures ----

struct FullOut { float4 Clip : SV_Position; float2 Uv : TEXCOORD0; };
FullOut FullVS(uint i : SV_VertexID)
{
    FullOut o;
    o.Uv = float2((i << 1) & 2, i & 2);
    o.Clip = float4(o.Uv * float2(2, -2) + float2(-1, 1), 0, 1);
    return o;
}

// The car mirrored by a polished ground: the more blurred, the higher over the ground what is mirrored stands.
float3 Floor(float3 colour, float3 from, float3 hit, float3 relief, float2 screen, float2 pixel)
{
    if (FloorMirror <= 0)
    {
        return colour;
    }
    screen += relief.xz * 0.02;
    float height = 0, weight = 0;
    float far = length(hit - from), s, c;
    sincos(Angle(pixel), s, c);
    // First how high what is mirrored here stands, then as much blur as the distance asks for.
    float wide = 0.06 * FloorRough / max(far, 0.5);
    int i;
    [loop] for (i = 0; i < 16; i++)
    {
        float2 at = screen + float2(Disc[i].x * c - Disc[i].y * s, Disc[i].x * s + Disc[i].y * c) * wide * float2(Size.y / Size.x, 1) * 2;
        float w = MirrorMap.SampleLevel(Smooth, at, 0).a;
        height += MirrorHeight.SampleLevel(Smooth, at, 0).r;
        weight += w;
    }
    height = (weight > 0) ? height / weight : 0;
    wide = FloorRough * height / max(far, 0.5) * 0.9;
    float4 car = 0;
    [loop] for (i = 0; i < 16; i++)
    {
        float2 at = screen + float2(Disc[i].x * c - Disc[i].y * s, (Disc[i].x * s + Disc[i].y * c) * 1.8) * wide * float2(Size.y / Size.x, 1);
        car += MirrorMap.SampleLevel(Smooth, at, 0);
    }
    car /= 16;
    float front = saturate((from.y - hit.y) / max(far, 0.001));
    float f = FloorMirror * (0.06 + 0.94 * pow(1 - front, 4)) * exp(-height * FloorRough * 2.2);
    colour = colour * (1 - f * car.a) + min(car.rgb, 8) * f;
    return colour;
}

// The ground is a thing of its own: near the car the photograph keeps its light and tint, the grain is the ground's picture.
float3 OwnGround(float3 colour, float3 seen, float3 hit, float spread, out float3 relief)
{
    float2 at = hit.xz * Laid.x;
    float share = Laid.y * (1 - smoothstep(Laid.w * 0.4, Laid.w, length(hit.xz - Capture.xz)));
    if (Roof.w > 0.5)
    {
        // The asphalt is a strip of its own that melts into the photograph before its edges.
        float x = hit.x - Capture.x;
        share *= smoothstep(0.2, 1.2, min(Walls.y - x, Walls.x + x));
    }
    float2 bump = (LightMap.Sample(Fine, at).rg * 2 - 1) * Laid.z * share;
    relief = normalize(float3(bump.x, 1, bump.y));
    float3 mean = ToneMap.SampleLevel(Fine, at, 20).rgb, grain = ToneMap.Sample(Fine, at).rgb / max(mean, 0.01);
    float3 wide = (HasBackdrop > 0.5) ? colour : FromPanorama(seen, max(spread, (Roof.w > 0.5) ? 0.02 : 0.06));
    float sun = Harmonics[0].w, lit = (sun > 0.01) ? lerp(1, saturate(dot(relief, SunDirection)) / max(SunDirection.y, 0.05), sun) : 1 + dot(relief.xz, float2(0.5, 0.3));
    return lerp(colour, wide * grain * lit, share);
}

// What the car's own lamps add on the ground, 1 = a white matt sheet in the scenery's light.
float3 Lamps(float3 at)
{
    float3 sum = 0;
    [loop] for (int i = 0; i < 4; i++)
    {
        if (LampWay[i].w > 0)
        {
            float3 to = at - LampAt[i].xyz;
            float far2 = dot(to, to) + 0.02;
            float3 way = to * rsqrt(far2);
            float along = dot(way, LampWay[i].xyz);
            float cone = (LampAt[i].w > 0) ? smoothstep(LampAt[i].w, lerp(LampAt[i].w, 1, 0.97), along) : smoothstep(-0.2, 0.9, along);
            sum += LampLight[i].rgb * LampWay[i].w * cone * saturate(-way.y + 0.02) / far2;
        }
    }
    return sum;
}

// What is round the car, the ground with the car's shade and, on a polished onGround, the car in it.
float4 SceneryPS(FullOut v) : SV_Target
{
    float4 q = mul(float4(v.Uv * float2(2, -2) + float2(-1, 1), 1, 1), InverseViewProjection);
    float4 o = mul(float4(v.Uv * float2(2, -2) + float2(-1, 1), 0, 1), InverseViewProjection);
    float3 from = o.xyz / o.w, d = normalize(q.xyz / q.w - from);
    float3 hit;
    bool onGround;
    float3 seen = Meet(from, d, hit, onGround);
    float spread = max(length(ddx(d)), length(ddy(d)));
    if (onGround || Roof.w > 0.5)
    {
        // Looked at from near the ground the photograph is stretched: no finer than it is, no coarser than it must be.
        float far = length(hit - from), away = length(hit - Capture);
        spread *= far / away;
    }
    float3 colour = (HasBackdrop > 0.5) ? Backdrop.SampleLevel(Round, PanoramaUv(seen), 0).rgb : FromPanorama(seen, spread);
    if (onGround)
    {
        float3 relief = float3(0, 1, 0);
        if (Laid.y > 0)
        {
            colour = OwnGround(colour, seen, hit, spread, relief);
        }
        float3 bare = colour / max(dot(colour, float3(0.3, 0.6, 0.1)), 0.001);
        colour = colour * GroundLight(hit.xz, v.Clip.xy) + bare * Lamps(hit) * clamp(dot(colour, float3(0.3, 0.6, 0.1)), 0.04, 0.3);
        colour = Floor(colour, from, hit, relief, v.Uv, v.Clip.xy);
    }
    return float4(colour, 1);
}

// One side of the cube from the panorama. Turn 0: the cube is in the world's directions, PanoramaUv turns them.
float3 Side(float2 uv, uint side)
{
    float u = uv.x * 2 - 1, v = 1 - uv.y * 2;
    switch (side)
    {
        case 0: return normalize(float3(1, v, -u));
        case 1: return normalize(float3(-1, v, u));
        case 2: return normalize(float3(u, 1, -v));
        case 3: return normalize(float3(u, -1, v));
        case 4: return normalize(float3(u, v, 1));
        default: return normalize(float3(-u, v, -1));
    }
}

cbuffer Filter : register(b2)
{
    float FilterSide, FilterRough, FilterSize, FilterUnused;
};

float4 SidePS(FullOut v) : SV_Target
{
    float3 sum = 0;
    for (int y = 0; y < 2; y++)
    {
        for (int x = 0; x < 2; x++)
        {
            sum += Picture.SampleLevel(Round, PanoramaUv(Side(v.Uv + (float2(x, y) - 0.5) * 0.5 / FilterSize, (uint) FilterSide)), 0).rgb;
        }
    }
    return float4(sum / 4, 1);
}

// The light a surface of this roughness mirrors round a direction (GGX, 256 directions out of the cube's smaller levels).
float4 FilterPS(FullOut v) : SV_Target
{
    float3 n = Side(v.Uv, (uint) FilterSide);
    if (FilterRough < 0.01)
    {
        return float4(Light.SampleLevel(Smooth, n, 0).rgb, 1);
    }
    float3 up = (abs(n.y) < 0.9) ? float3(0, 1, 0) : float3(1, 0, 0);
    float3 t = normalize(cross(up, n)), b = cross(n, t);
    float a = FilterRough * FilterRough, a2 = a * a;
    float3 sum = 0;
    float weight = 0;
    const uint count = 256;
    [loop] for (uint i = 0; i < count; i++)
    {
        float2 x = float2((i + 0.5) / count, reversebits(i) * 2.3283064365386963e-10);
        float cosine = sqrt((1 - x.x) / (1 + (a2 - 1) * x.x)), sine = sqrt(1 - cosine * cosine);
        float s, c;
        sincos(2 * Pi * x.y, s, c);
        float3 h = t * (sine * c) + b * (sine * s) + n * cosine;
        float3 l = 2 * dot(n, h) * h - n;
        float nl = dot(n, l);
        if (nl > 0)
        {
            float k = (cosine * cosine) * (a2 - 1) + 1;
            float pdf = a2 / (Pi * k * k) / 4;
            float level = 0.5 * log2(6 * 512.0 * 512.0 / (count * pdf * 4 * Pi)) + 0.5;
            sum += Light.SampleLevel(Smooth, l, max(level, 0)).rgb * nl;
            weight += nl;
        }
    }
    return float4(sum / max(weight, 1e-4), 1);
}

// ---- the screen ----

// Khronos' PBR neutral: colours stay what they are, only the brightest lights are pressed together.
float3 Film(float3 c)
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

// Every sample gets its tone before they are averaged: bright edges stay smooth.
float4 ResolvePS(FullOut v) : SV_Target
{
    uint width, height, count;
    Samples.GetDimensions(width, height, count);
    float3 sum = 0;
    [loop] for (uint i = 0; i < count; i++)
    {
        sum += Film(max(Samples.Load(int2(v.Clip.xy), i).rgb, 0));
    }
    return float4(sum / count, Blur);       // Blur: the share of this frame in the still picture
}

// A quarter of the size, the lights alone: the glow round them.
float4 GlowPS(FullOut v) : SV_Target
{
    uint width, height, count;
    Samples.GetDimensions(width, height, count);
    float3 sum = 0;
    [loop] for (int i = 0; i < 16; i++)
    {
        sum += min(max(Samples.Load(int2(v.Clip.xy) * 4 + int2(i % 4, i / 4), 0).rgb * Exposure - 1, 0), 12);
    }
    return float4(sum / 16, 1);
}

float4 ShowPS(FullOut v) : SV_Target
{
    float3 c = Picture.Load(int3(v.Clip.xy, 0)).rgb, glow = 0;
    for (int i = 1; i < 6; i++)
    {
        glow += MirrorMap.SampleLevel(Smooth, v.Uv, i).rgb;
    }
    c += glow * 0.012;
    c = saturate(c);
    c = (c <= 0.0031308) ? c * 12.92 : 1.055 * pow(c, 1 / 2.4) - 0.055;
    return float4(c + (frac(52.9829189 * frac(dot(v.Clip.xy, float2(0.06711056, 0.00583715)))) - 0.5) / 255, 1);
}

// ---- the games' own places: FM4's home screens, FM3's menu tracks, FH's autoshow, paint shop and workshop ----

cbuffer Home : register(b3)
{
    float4 Place;           // what is added to the vertices; scale of the light
    float4 Piece;           // the kind (GameHome.Look), has a lightmap, bare (no car), the most a texel may give
    float4 LightmapAt;      // offset, scale
    float4 C0, C1, C2, C3;  // the game's own numbers for the piece
    float4 Dark, Bright;    // the ends of the lightmap; w of Dark: the photograph's own scale
    float4 PlaceShade;           // the ambient light where no lightmap says more
};

struct HomeIn { float3 Position : POSITION; float3 Normal : NORMAL; float2 Uv : TEXCOORD0; float2 Uv2 : TEXCOORD1; float4 Colour : COLOR0; float2 Uv3 : TEXCOORD2; };
struct HomeOut { float4 Clip : SV_Position; float4 Uvs : TEXCOORD0; float3 Position : TEXCOORD1; float3 Normal : TEXCOORD2; float4 Colour : COLOR0; float2 Uv3 : TEXCOORD3; };

HomeOut HomeVS(HomeIn v)
{
    HomeOut o;
    o.Position = (Piece.x == 6) ? Eye + v.Position * 0.05 : v.Position + Place.xyz;     // a sky is as far from everywhere
    o.Clip = mul(float4(o.Position, 1), ViewProjection);
    o.Clip.z = (Piece.x == 6) ? o.Clip.w * 0.999999 : o.Clip.z;
    o.Uvs = float4(v.Uv, v.Uv2);
    o.Uv3 = v.Uv3;
    o.Normal = v.Normal;
    o.Colour = v.Colour;
    return o;
}

// The relief of a normal map without tangents in the vertices.
float3 Raised(float3 n, float3 at, float2 uv, float2 bump)
{
    float3 px = ddx(at), py = ddy(at), a = cross(py, n), b = cross(n, px);
    float2 ux = ddx(uv), uy = ddy(uv);
    float3 t = a * ux.x + b * uy.x, s = a * ux.y + b * uy.y;
    float size = rsqrt(max(max(dot(t, t), dot(s, s)), 1e-20));
    return normalize(n * sqrt(saturate(1 - dot(bump, bump))) + t * size * bump.x + s * size * bump.y);
}

float4 HomeColour(HomeOut v)
{
    float3 view = normalize(Eye - v.Position), n = normalize(v.Normal), relief = float3(0, 1, 0);
    float3 flat = normalize(cross(ddx(v.Position), ddy(v.Position)));
    bool bare = Piece.z > 0.5, ground = abs(flat.y) > 0.9 && v.Position.y < Ground + 0.25;
    float3 baked = (Piece.y > 0.5) ? lerp(Dark.rgb, Bright.rgb, LightMap.Sample(Fine, v.Uvs.zw * LightmapAt.zw + LightmapAt.xy).rgb) : 1;
    float3 colour;
    float alpha = 1;
    if (Piece.x < 0.5)
    {
        colour = ColourMap.Sample(Fine, v.Uvs.xy).rgb * Dark.w;
    }
    else if (Piece.x < 1.5)
    {
        float4 t = ColourMap.Sample(Fine, v.Uvs.xy * C0.xy);
        colour = t.rgb * C0.z;
        alpha = t.a;
    }
    else if (Piece.x < 2.5)
    {
        // HS_RDBLND_REFLNORM: the stones' picture by the metre, in two tones shared out by a value map, then the lightmap.
        float2 metre = (v.Position.xz - Place.xz) * float2(1, -1);
        float4 stone = ColourMap.Sample(Fine, metre * C1.x);
        float tone = ToneMap.Sample(Fine, v.Uvs.zw * C1.yz).r;
        colour = lerp(stone.rgb * C0.rgb, stone.rgb + C2.rgb, tone) * baked;
        float2 bump = NormalMap.Sample(Fine, metre * max(C3.x, 0.001)).rg * 2 - 1;
        relief = normalize(float3(bump.x, 1.5, bump.y));
        float front = 1 - saturate(dot(relief, view));
        float3 sky = bare ? 0 : Mirrored.SampleLevel(Smooth, reflect(-view, relief), 4).rgb / Place.w;
        colour += sky * stone.a * pow(front, 5) * 0.25;
        alpha = v.Colour.a;
    }
    else if (Piece.x < 3.5)
    {
        float4 t = ColourMap.Sample(Fine, v.Uvs.xy);
        float3 light = bare ? 0.35 : (Ambient(float3(0, 1, 0)) * 0.8 + SunLight * 0.6) / Place.w;
        colour = t.rgb * v.Colour.rgb * ((Piece.y > 0.5) ? baked : light);
        alpha = t.a;
    }
    else if (Piece.x < 4.5)
    {
        float4 t = ColourMap.Sample(Fine, v.Uvs.xy);
        colour = t.rgb * v.Colour.rgb;
    }
    else if (Piece.x == 6)
    {
        return float4(min(ColourMap.Sample(Fine, v.Uvs.xy).rgb * v.Colour.rgb * Place.w, Piece.w), v.Colour.a);
    }
    else if (Piece.x == 7)
    {
        // FH: colour x (lightmap + shade x ambient light), then what it mirrors by its gloss.
        float2 uv = v.Uvs.xy * C0.xy;
        float shade = ExtraMap.Sample(Fine, v.Uvs.zw).r;
        float3 gloss = ToneMap.Sample(Fine, uv).rgb;
        float2 bump = NormalMap.Sample(Fine, v.Uvs.xy * C1.yz).rg * 2 - 1;
        relief = Raised((dot(n, view) < 0) ? -n : n, v.Position, v.Uvs.xy * C1.yz, bump * saturate(C1.w));
        float3 light = ((Piece.y > 0.5) ? LightMap.Sample(Fine, v.Uvs.zw).rgb : PlaceShade.rgb * 2) + shade * PlaceShade.rgb;
        colour = ColourMap.Sample(Fine, uv).rgb * C0.z * light;
        float rough = saturate(1 - log2(max(C1.x, 1)) / 8);
        colour += bare ? 0 : Mirrored.SampleLevel(Smooth, reflect(-view, relief), 1 + rough * 5).rgb / Place.w * gloss * shade * saturate(C2.x) * 0.15;
    }
    else if (Piece.x == 8)
    {
        colour = (ColourMap.Sample(Fine, v.Uvs.xy * C0.xy).rgb * PlaceShade.rgb + ToneMap.Sample(Fine, v.Uvs.xy * C0.xy).rgb) * C0.z;
    }
    else if (Piece.x == 9)
    {
        float noise = NormalMap.Sample(Fine, v.Uv3 * C1.zw).g;
        colour = lerp(ColourMap.Sample(Fine, v.Uvs.xy * C0.xy).rgb, ToneMap.Sample(Fine, v.Uvs.xy * C0.zw).rgb, noise) * v.Colour.a;
        colour *= LightMap.Sample(Fine, v.Uvs.zw).rgb + ExtraMap.Sample(Fine, v.Uvs.zw).r * PlaceShade.rgb;
    }
    else if (Piece.x == 10)
    {
        colour = v.Colour.rgb;
        alpha = v.Colour.a;
    }
    else if (Piece.x == 11)
    {
        float4 t = ColourMap.Sample(Fine, v.Uvs.xy * C0.xy);
        float3 light = bare ? 1 : (Ambient(n) + SunLight * saturate(abs(dot(n, SunDirection)))) / Place.w * 0.8;
        colour = t.rgb * v.Colour.rgb * ((Piece.y > 0.5) ? baked : light);
        alpha = t.a * v.Colour.a;
    }
    else if (Piece.x == 12)
    {
        float3 a = ColourMap.Sample(Fine, v.Uvs.xy * C1.xy).rgb * C2.rgb * ((C0.x > 0.5) ? v.Colour.rgb : 1);
        float3 b = ToneMap.Sample(Fine, v.Uv3 * C1.zw).rgb * C3.rgb;
        colour = lerp(a, b, ExtraMap.Sample(Fine, v.Uvs.zw).r) * baked;
    }
    else if (Piece.x == 13)
    {
        // The road by the metre, darker where the tyres went.
        float3 stone = ColourMap.Sample(Fine, (v.Position.xz - Place.xz) * float2(1, -1) * C0.x).rgb + C1.rgb;
        colour = stone * lerp(C2.rgb, 1, ToneMap.Sample(Fine, v.Uv3).b) * baked;
    }
    else
    {
        // HS_DIFFSPECR: what it mirrors by its second picture, as much as that says.
        float3 gloss = ToneMap.Sample(Fine, v.Uvs.xy * C1.xy).rgb;
        colour = ColourMap.Sample(Fine, v.Uvs.xy * C1.xy).rgb * C0.w;
        colour += bare ? 0 : Mirrored.SampleLevel(Smooth, reflect(-view, float3(0, 1, 0)), 2).rgb / Place.w * gloss.g * C0.y * 0.5;
        alpha = 1;
    }
    colour = max(colour, 0) * Place.w;
    if (bare)
    {
        return float4(min(colour, Piece.w), alpha);
    }
    if (ground)
    {
        colour *= GroundLight(v.Position.xz, v.Clip.xy);
        colour = (v.Position.y < Ground + 0.06) ? Floor(colour, Eye, v.Position, relief, v.Clip.xy / Size, v.Clip.xy) : colour;
    }
    return float4(colour, alpha);
}

float4 HomePS(HomeOut v) : SV_Target
{
    return HomeColour(v);
}

float4 HomeCutPS(HomeOut v) : SV_Target
{
    float4 c = HomeColour(v);
    float alpha = saturate((c.a - 0.45) / max(fwidth(c.a), 0.001) + 0.5);
    clip(alpha - 0.01);
    return float4(c.rgb, alpha);
}

// The cube as a panorama, front in the middle of its first column (PanoramaUv with Turn 0).
float4 RoundPS(FullOut v) : SV_Target
{
    float s, c, sine, cosine;
    sincos(v.Uv.x * 2 * Pi, s, c);
    sincos(v.Uv.y * Pi, sine, cosine);
    return float4(Light.SampleLevel(Smooth, float3(sine * s, cosine, -sine * c), 0).rgb, 1);
}
